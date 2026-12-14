using System.Collections;
using Bolt;
using HarmonyLib;
using RedLoader;
using SonsSdk.Networking;
using UdpKit;

namespace WaterWells;

// The host owns every dig site and every well's water. Clients send their digs and draws, the host answers with the new state.
// Alone, nothing is sent.
// A packet is one raw UDP datagram that is never sent again when lost: the hello is retried until the host's whole
// answer (ended by a "done" with its count) arrived, and a change of one site or well is sent twice.
public class Net : Packets.NetEvent
{
    const byte HelloMsg = 1, DigMsg = 2, SiteMsg = 3, WaterMsg = 4, DrawMsg = 5, UpgradeMsg = 6, CrankMsg = 7, DoneMsg = 8;
    const int Retries = 5, PerFrame = 25;
    const float RetryAfter = 2, Again = 0.3f;

    public static readonly Net Event = new();
    public override string Id => "WaterWells_Net";

    static GlobalTargets Out => Core.Client ? GlobalTargets.OnlyServer : GlobalTargets.Others;

    static void V3(UdpPacket p, Vector3 v) { p.WriteFloat(v.x); p.WriteFloat(v.y); p.WriteFloat(v.z); }
    static Vector3 V3(UdpPacket p) => new(p.ReadFloat(), p.ReadFloat(), p.ReadFloat());

    // Client, on joining: ask for every site and well, and ask again every couple of seconds (a few times) until the
    // host's whole answer is in.
    static int _asks, _got;
    static bool _done, _asking;

    public static void Hello()
    {
        if (!Core.Client) return;
        _asks = 0;
        _done = false;
        SendHello();
        if (!_asking) Retry().RunCoro();
    }

    static void SendHello()
    {
        _asks++;
        _got = 0;
        var p = Event.NewPacket(1, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(HelloMsg);
        Event.Send(p);
    }

    static IEnumerator Retry()
    {
        _asking = true;
        while (Core.Client && Core.InGame && _asks < Retries)
        {
            yield return new WaitForSeconds(RetryAfter);
            if (_done || !Core.Client || !Core.InGame) break;
            Core.Log("no full answer from the host yet, asking again");
            SendHello();
        }
        _asking = false;
    }

    // Host: the answer to one hello, a few packets per frame (a burst in one frame loses some), then the count.
    static IEnumerator Answer(BoltConnection to)
    {
        var sites = Sites.All.ToArray();
        var wells = Wells.All.ToArray();
        var sent = 0;
        foreach (var s in sites)
        {
            if (!Core.InGame) yield break;
            SendSite(s, false, to);
            if (++sent % PerFrame == 0) yield return null;
        }
        foreach (var w in wells)
        {
            if (!Core.InGame) yield break;
            SendWater(w, false, to);
            if (++sent % PerFrame == 0) yield return null;
        }
        var p = Event.NewPacket(5, to);
        p.Packet.WriteByte(DoneMsg);
        p.Packet.WriteInt(sent);
        Event.Send(p);
    }

    public static void Dig(Vector3 at, float yaw)
    {
        var p = Event.NewPacket(17, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(DigMsg);
        V3(p.Packet, at);
        p.Packet.WriteFloat(yaw);
        Event.Send(p);
    }

    // Host: a site's state (or that it is gone), sent again a moment later in case the first one was lost.
    public static void Site(Site s, bool gone = false)
    {
        if (!Core.Online || Core.Client) return;
        SendSite(s, gone, null);
        Later(() => SendSite(s, gone, null)).RunCoro();
    }

    static void SendSite(Site s, bool gone, BoltConnection to)
    {
        var p = to != null ? Event.NewPacket(32, to) : Event.NewPacket(32, GlobalTargets.Others);
        p.Packet.WriteByte(SiteMsg);
        V3(p.Packet, s.Pos);
        p.Packet.WriteFloat(s.Yaw);
        p.Packet.WriteInt(s.Digs);
        p.Packet.WriteBool(s.Ghost);
        p.Packet.WriteBool(gone);
        Event.Send(p);
    }

    // Host: a well's water and its bucket's, and whether the crank just brought a bucketful up (everyone plays it).
    // The repeat a moment later carries the water then, and never the crank (it would play twice).
    public static void Water(Well w, bool crank = false)
    {
        if (!Core.Online || Core.Client) return;
        SendWater(w, crank, null);
        Later(() => { if (Wells.All.Contains(w)) SendWater(w, false, null); }).RunCoro();
    }

    static void SendWater(Well w, bool crank, BoltConnection to)
    {
        var p = to != null ? Event.NewPacket(22, to) : Event.NewPacket(22, GlobalTargets.Others);
        p.Packet.WriteByte(WaterMsg);
        V3(p.Packet, w.Pos);
        p.Packet.WriteFloat(w.Vol);
        p.Packet.WriteFloat(w.Bucket);
        p.Packet.WriteBool(crank);
        Event.Send(p);
    }

    static IEnumerator Later(Action a)
    {
        yield return new WaitForSeconds(Again);
        if (Core.InGame && Core.Online && Core.Host) Core.Safe(a);
    }

    public static void Draw(Well w)
    {
        var p = Event.NewPacket(13, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(DrawMsg);
        V3(p.Packet, w.Pos);
        Event.Send(p);
    }

    public static void Upgrade(Well w, int kind, Vector3 me)
    {
        var p = Event.NewPacket(29, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(UpgradeMsg);
        V3(p.Packet, w.Pos);
        p.Packet.WriteInt(kind);
        V3(p.Packet, me);
        Event.Send(p);
    }

    public static void Crank(Well w)
    {
        var p = Event.NewPacket(13, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(CrankMsg);
        V3(p.Packet, w.Pos);
        Event.Send(p);
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        if (!Core.InGame) return;
        try { Handle(packet, from); }
        catch (Exception e) { Core.Err(e); }
    }

    static void Handle(UdpPacket packet, BoltConnection from)
    {
        switch (packet.ReadByte())
        {
            case HelloMsg when Core.Host && from != null:
                Answer(from).RunCoro();
                break;
            case DoneMsg when Core.Client:
            {
                var n = packet.ReadInt();
                // Every part may be lost on its own: only a complete answer ends the asking.
                if (_got >= n) _done = true;
                Core.Log($"host answered: {_got}/{n} sites and wells");
                break;
            }
            case DigMsg when Core.Host:
                Sites.Dig(V3(packet), packet.ReadFloat());
                break;
            case SiteMsg when Core.Client:
                _got++;
                Sites.Heard(V3(packet), packet.ReadFloat(), packet.ReadInt(), packet.ReadBool(), packet.ReadBool());
                break;
            case WaterMsg when Core.Client:
                _got++;
                Wells.Heard(V3(packet), packet.ReadFloat(), packet.ReadFloat(), packet.ReadBool());
                break;
            case DrawMsg when Core.Host:
                if (Wells.Near(V3(packet), 0.6f) is { } at) Wells.Take(at);
                break;
            case UpgradeMsg when Core.Host:
            {
                var w = Wells.Near(V3(packet), 0.6f);
                var k = packet.ReadInt();
                var me = V3(packet);
                if (w != null) Upgrades.Request(w, k, me);
                break;
            }
            case CrankMsg when Core.Host:
                Bucket.Crank(Wells.Near(V3(packet), 0.6f));
                break;
        }
    }
}

// Bolt reports some SonsSdk packets as lost (they are raw, so Bolt has no record of them) and then throws a
// NullReferenceException in EventChannel.Lost for each. The lost "packet" is null for them; skip those.
[HarmonyPatch(typeof(BoltConnection), "PacketLost")]
static class SdkPacketLostFix
{
    static bool Prefix(Bolt.Packet packet) => packet != null;
}
