using Bolt;
using SonsSdk.Networking;
using UdpKit;

namespace WaterWells;

// The host owns every dig site and every well's water. Clients send their digs and draws, the host answers with the new state.
// Alone, nothing is sent.
public class Net : Packets.NetEvent
{
    const byte HelloMsg = 1, DigMsg = 2, SiteMsg = 3, WaterMsg = 4, DrawMsg = 5, UpgradeMsg = 6, CrankMsg = 7, TroughMsg = 8;

    public static readonly Net Event = new();
    public override string Id => "WaterWells_Net";

    static GlobalTargets Out => Core.Client ? GlobalTargets.OnlyServer : GlobalTargets.Others;

    static void V3(UdpPacket p, Vector3 v) { p.WriteFloat(v.x); p.WriteFloat(v.y); p.WriteFloat(v.z); }
    static Vector3 V3(UdpPacket p) => new(p.ReadFloat(), p.ReadFloat(), p.ReadFloat());

    public static void Hello()
    {
        if (!Core.Client) return;
        var p = Event.NewPacket(1, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(HelloMsg);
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

    public static void Site(Site s, bool gone = false)
    {
        if (!Core.Online || Core.Client) return;
        var p = Event.NewPacket(32, GlobalTargets.Others);
        p.Packet.WriteByte(SiteMsg);
        V3(p.Packet, s.Pos);
        p.Packet.WriteFloat(s.Yaw);
        p.Packet.WriteInt(s.Digs);
        p.Packet.WriteBool(s.Ghost);
        p.Packet.WriteBool(gone);
        Event.Send(p);
    }

    public static void Water(Well w)
    {
        if (!Core.Online || Core.Client) return;
        var p = Event.NewPacket(17, GlobalTargets.Others);
        p.Packet.WriteByte(WaterMsg);
        V3(p.Packet, w.Pos);
        p.Packet.WriteFloat(w.Vol);
        Event.Send(p);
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

    // Host: the trough's level, and whether a bucket was just tipped into it (everyone plays the crank).
    public static void Trough(Well w, bool crank)
    {
        if (!Core.Online || Core.Client) return;
        var p = Event.NewPacket(18, GlobalTargets.Others);
        p.Packet.WriteByte(TroughMsg);
        V3(p.Packet, w.Pos);
        p.Packet.WriteFloat(w.TroughVol);
        p.Packet.WriteBool(crank);
        Event.Send(p);
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        if (!Core.InGame) return;
        try { Handle(packet); }
        catch (Exception e) { Core.Err(e); }
    }

    static void Handle(UdpPacket packet)
    {
        switch (packet.ReadByte())
        {
            case HelloMsg when Core.Host:
                foreach (var s in Sites.All) Site(s);
                foreach (var w in Wells.All)
                {
                    Water(w);
                    if (w.Trough) Trough(w, false);
                }
                break;
            case DigMsg when Core.Host:
                Sites.Dig(V3(packet), packet.ReadFloat());
                break;
            case SiteMsg when Core.Client:
                Sites.Heard(V3(packet), packet.ReadFloat(), packet.ReadInt(), packet.ReadBool(), packet.ReadBool());
                break;
            case WaterMsg when Core.Client:
                Wells.Heard(V3(packet), packet.ReadFloat());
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
                Troughs.Crank(Wells.Near(V3(packet), 0.6f));
                break;
            case TroughMsg when Core.Client:
            {
                var w = Wells.Near(V3(packet), 0.6f);
                var vol = packet.ReadFloat();
                var crank = packet.ReadBool();
                if (w != null) Troughs.Heard(w, vol, crank);
                break;
            }
        }
    }
}
