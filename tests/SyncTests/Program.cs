using GTA.Math;
using Lidgren.Network;
using RageCoop.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SyncTests
{
    internal static class Program
    {
        private static int _failed, _passed;
        private static void Check(bool ok, string what)
        {
            if (ok) { _passed++; } else { _failed++; }
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
        }

        private static int Main()
        {
            Console.WriteLine("Rules"); Rules();
            Console.WriteLine("Packets"); PacketFormats();
            Console.WriteLine("Server relay, clean network"); Relay(0);
            Console.WriteLine("Server relay, 25% packet loss"); Relay(0.25);
            Console.WriteLine($"{_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void Rules()
        {
            var rnd = new Random(1);
            Vector3 V() => new Vector3((float)rnd.NextDouble() * 600, (float)rnd.NextDouble() * 600, 0);
            bool someoneSpawns = true, mergeOpposite = true, oneDoorOwner = true;
            for (int n = 0; n < 20000; n++)
            {
                int host = rnd.Next(3);
                var ps = Enumerable.Range(0, 3).Select(i => new PlayerView(rnd.Next(int.MinValue, int.MaxValue), i == host, V())).ToArray();
                IEnumerable<PlayerView> Not(PlayerView p) => ps.Where(x => x.ID != p.ID);
                someoneSpawns &= ps.Any(p => !SyncRules.ShouldDefer(p, Not(p), true));
                bool a = rnd.Next(2) == 0, b = rnd.Next(2) == 0;
                bool r1 = SyncRules.RemoteWins(a, b, SyncRules.Outranks(ps[0].ID, ps[0].IsHost, ps[1].ID, ps[1].IsHost));
                bool r2 = SyncRules.RemoteWins(b, a, SyncRules.Outranks(ps[1].ID, ps[1].IsHost, ps[0].ID, ps[0].IsHost));
                mergeOpposite &= r1 != r2;
                var door = V();
                oneDoorOwner &= ps.Count(p => SyncRules.IsDoorAuthority(door, p, Not(p))) == 1;
            }
            Check(someoneSpawns, "there is always a player spawning traffic");
            Check(mergeOpposite, "both clients keep the same twin");
            Check(oneDoorOwner, "every door has exactly one player in charge");
            var h = new PlayerView(9, true, new Vector3(0, 0, 0));
            PlayerView G(float x) => new PlayerView(1, false, new Vector3(x, 0, 0));
            Check(SyncRules.ShouldDefer(G(100), new[] { h }, false) && !SyncRules.ShouldDefer(h, new[] { G(100) }, false), "guest next to host defers, host doesn't");
            Check(!SyncRules.ShouldDefer(G(180), new[] { h }, false) && SyncRules.ShouldDefer(G(180), new[] { h }, true), "no flip-flopping between 150 and 220 m");
            Check(SyncRules.HeadingDelta(350, 10) == 20 && SyncRules.HeadingDelta(10, 350) == -20 && SyncRules.HeadingDelta(-179, 179) == -2, "heading wraps around");
            var ms = new[] { new StoryMarker { Position = new Vector3(0, 0, 0) }, new StoryMarker { Position = new Vector3(3, 0, 0), IsPoint = true }, new StoryMarker { Position = new Vector3(1, 0, 0), IsPoint = true } };
            Check(StoryRules.FindObjective(ms, new Vector3(0, 0, 0), 4) == 2 && StoryRules.FindObjective(ms, new Vector3(50, 0, 0), 4) == -1, "nearest place to go, not people or cars");
            Check(StoryRules.CanDisableTrigger(0) && StoryRules.CanDisableTrigger(1) && !StoryRules.CanDisableTrigger(2) && !StoryRules.CanDisableTrigger(-1), "only live mission triggers are turned off");
            Check(StoryRules.SameMarkers(ms, ms.ToArray()) && !StoryRules.SameMarkers(ms, ms.Take(2).ToArray()), "unchanged markers aren't sent again");
            Vector3? tried = null; var spot = new Vector3(10, 0, 0); var far = new Vector3(60, 0, 0);
            Check(!StoryRules.Arrives(new Vector3(7, 0, 0), far, spot, ref tried) && StoryRules.Arrives(new Vector3(9, 0, 0), far, spot, ref tried) && !StoryRules.Arrives(spot, far, spot, ref tried), "arriving at an objective counts once");
            Check(StoryRules.Arrives(new Vector3(14, 0, 0), far, new Vector3(14, 0, 0), ref tried), "the next objective counts right away");
            StoryRules.Arrives(new Vector3(40, 0, 0), far, spot, ref tried);
            Check(!StoryRules.Arrives(spot, new Vector3(12, 0, 0), spot, ref tried) && StoryRules.Arrives(spot, far, spot, ref tried), "coming back counts again, but not if the leader is there");
            const int none = SyncRules.NoSeat;
            Check(SyncRules.ChooseSeat(true, 0) == 0 && SyncRules.ChooseSeat(true, 1) == 1 && SyncRules.ChooseSeat(true, none) == none, "friend driving: first free passenger seat, or none when full");
            Check(SyncRules.ChooseSeat(false, 0) == null && SyncRules.ChooseSeat(false, none) == null, "nobody driving: the driver's seat as usual");
            var north = new Vector3(0, 1, 0);
            var trailing = new[] { new PlayerView(1, false, new Vector3(0, 0, 0), north) };
            bool Pops(float x, float y) => SyncRules.WouldPopUp(new Vector3(x, y, 0), trailing, SyncRules.PopUpVehicleDistance);
            Check(Pops(0, 80) && Pops(60, 80) && Pops(0, -10), "a car appearing in front of a friend, or right next to them, is prevented");
            Check(!Pops(0, -60) && !Pops(0, 300) && !Pops(100, 5), "behind them, far away or to the side it may appear");
            Check(SyncRules.WouldPopUp(new Vector3(0, -60, 0), new[] { new PlayerView(1, false, new Vector3(0, 0, 0)) }, 160), "if we don't know where they look, be careful");
            Check(StoryRules.SharedWanted(2, 0, 0) == 0 && StoryRules.SharedWanted(0, 3, 0) == 3 && StoryRules.SharedWanted(1, 3, 3) == 1 && StoryRules.SharedWanted(3, 0, 3) == 0, "stars near a mission follow the leader's");
            // The game moves on by itself: prepare -> prepared, start -> playing, end -> ended
            int Settle(int s) => s == StoryWorld.Prepare ? StoryWorld.Prepared : s == StoryWorld.Start || s == StoryWorld.Resume ? StoryWorld.Playing : s == StoryWorld.End ? StoryWorld.Ended : s == StoryWorld.Reset ? 3 : s;
            int Run(int state, BreakStage leader, bool touched = true) { for (int i = 0; i < 10; i++) { var n = StoryWorld.Follow(leader, state, touched); if (n == 0) { break; } state = Settle(n); } return state; }
            Check(Run(3, BreakStage.Breaking) == StoryWorld.Playing && Run(Run(3, BreakStage.Breaking), BreakStage.Paused) == StoryWorld.Pause && Run(StoryWorld.Pause, BreakStage.Breaking) == StoryWorld.Playing, "a collapsing house collapses here too, with its pauses");
            Check(Run(3, BreakStage.Broken) == StoryWorld.Ended && Run(3, BreakStage.Whole) == 3, "joining late shows the ruin, and nothing breaks without the leader");
            Check(Run(StoryWorld.Ended, BreakStage.Ready) == StoryWorld.Prepared && Run(StoryWorld.Ended, BreakStage.Whole, false) == StoryWorld.Ended, "a retry resets it, but not what we broke in our own story");
            Check(StoryWorld.MapPieces.Distinct(StringComparer.OrdinalIgnoreCase).Count() == StoryWorld.MapPieces.Length && StoryWorld.MapPieces.Length <= 255 * 8 && StoryWorld.Breakables.Length <= 255, "world lists have no duplicates and fit");
            float half = (float)Math.Sqrt(0.5);
            Check(Math.Abs(SyncRules.RotationDelta(new Quaternion(0, 0, 0, 1), new Quaternion(half, 0, 0, half)) - 90) < 0.1 && SyncRules.RotationDelta(new Quaternion(0, 0, 0, 1), new Quaternion(0, 0, 0, -1)) < 0.1, "rotation difference");
            byte[] D(byte x) => Enumerable.Repeat(x, SyncRules.DentPoints.Length).ToArray();
            var ok = new VehicleDamageModel(); var broken = new VehicleDamageModel { BrokenDoors = 1 };
            Check(SyncRules.WasRepaired(broken, D(0), ok, D(0)) && SyncRules.WasRepaired(ok, D(50), ok, D(0)), "repairs are noticed");
            Check(!SyncRules.WasRepaired(ok, D(0), broken, D(50)) && !SyncRules.WasRepaired(broken, D(50), broken, D(48)), "new damage or noise isn't a repair");
            Check(SyncRules.IsOverdone(D(200), D(20)) && !SyncRules.IsOverdone(D(40), D(20)) && !SyncRules.IsOverdone(D(20), D(200)), "only far too many dents are undone");
            // A car that is off, corrected 30 times per second
            bool gentle = true, arrives = true;
            foreach (var speed in new[] { 0f, 10f, 40f })
            {
                float off = 9;
                for (int i = 0; i < 90; i++) { var c = SyncRules.CorrectionSpeed(off, speed); gentle &= c <= 16.1f && c / 30 <= off; off -= c / 30; }
                arrives &= off < 0.5f;
            }
            Check(gentle && arrives, "cars return to their place without overshooting or being shot away");
            Check(SyncRules.ShouldSnap(11, 0, 0) && SyncRules.ShouldSnap(3, 0, 900) && !SyncRules.ShouldSnap(3, 0, 100) && !SyncRules.ShouldSnap(1, 0, 5000) && !SyncRules.ShouldSnap(5, 40, 5000), "a car that's stuck is put in place, a slightly late one isn't");
            Quaternion Yaw(double deg) => new Quaternion(0, 0, (float)Math.Sin(deg * Math.PI / 360), (float)Math.Cos(deg * Math.PI / 360));
            var pitched = new Quaternion((float)Math.Sin(Math.PI / 12), 0, 0, (float)Math.Cos(Math.PI / 12));
            Vector3 A(Quaternion q) => SyncRules.ToGameAngles(q);
            Check(Math.Abs(A(Yaw(90)).Z - 90) < 0.1 && Math.Abs(A(Yaw(-30)).Z + 30) < 0.1 && Math.Abs(A(pitched).X - 30) < 0.1, "rotation to angles");
            Check(Math.Abs(A(SyncRules.RelativeRotation(Yaw(50), Yaw(80))).Z - 30) < 0.1 && Math.Abs(A(SyncRules.RelativeRotation(pitched, pitched)).X) < 0.1, "rotation relative to a vehicle");
            Check(SyncRules.RideSpot(new Vector3(0.4f, -1, 0.2f), 0.7f, false, true).Z >= 0.7f && SyncRules.RideSpot(new Vector3(0.4f, -1, 0.2f), 0.7f, false, false).Z == 0.2f, "standing is through the roof, sitting in the seat");
            Check(StoryRules.CountsAsKill(false, true) && !StoryRules.CountsAsKill(true, true) && !StoryRules.CountsAsKill(false, false), "only our own kills count, never allies");
            Check(StoryRules.IsLocked(1) && StoryRules.IsLocked(4) && !StoryRules.IsLocked(0), "door states");
            Check(StoryBuildings.Doors.Distinct().Count() == StoryBuildings.Doors.Length && StoryBuildings.Doors.Length <= 255 * 8 && StoryBuildings.Interiors.Length <= 255 && StoryBuildings.Furnished.Sum(x => x.Sets.Length) <= 255, "building lists have no duplicates and fit");
            Check(SyncRules.DensityFor(0, 20) == 1 && SyncRules.DensityFor(20, 20) == 0 && SyncRules.DensityFor(500, -1) == 1 && SyncRules.DensityFor(0, 0) == 0, "density limits");
        }

        private static T RoundTrip<T>(T p, NetPeer peer, T into = null) where T : Packet, new()
        {
            var o = peer.CreateMessage(); p.Pack(o);
            var i = (NetIncomingMessage)Activator.CreateInstance(typeof(NetIncomingMessage), true);
            i.Data = o.Data.Take(o.LengthBytes).ToArray(); i.LengthBits = o.LengthBits;
            i.ReadByte();
            var r = into ?? new T(); r.Deserialize(i);
            if (i.Position != o.LengthBits) { throw new Exception($"{typeof(T).Name}: read {i.Position} of {o.LengthBits} bits"); }
            return r;
        }

        private static Packets.PedSync Ped(int id, int owner, Vector3 pos, bool scripted = false) => new Packets.PedSync
        {
            ID = id, OwnerID = owner, Position = pos, Health = 200, Speed = 1, ModelHash = 77, Clothes = new byte[36],
            Flags = PedDataFlags.IsFullSync | (scripted ? PedDataFlags.IsScripted : 0)
        };
        private static Packets.VehicleSync Veh(int id, int owner, Vector3 pos) => new Packets.VehicleSync
        {
            ID = id, OwnerID = owner, Position = pos, ModelHash = 88, Colors = new byte[] { 1, 2 }, Mods = new Dictionary<int, int> { { 1, 2 } },
            LicensePlate = "TEST", Flags = VehicleDataFlags.IsFullSync | VehicleDataFlags.Repaired | VehicleDataFlags.IsScripted
        };

        private static void PacketFormats()
        {
            var peer = new NetPeer(new NetPeerConfiguration("t"));
            var p = RoundTrip(Ped(1, 2, new Vector3(1, 2, 3), true), peer);
            Check(p.Flags == (PedDataFlags.IsFullSync | PedDataFlags.IsScripted) && p.Position.Z == 3 && p.ModelHash == 77, "ped, incl. new flag");
            var at = new Attachment { ParentID = 44, Offset = new Vector3(1, 2, 3), Rotation = new Quaternion(0, 0, 0, 1) };
            var held = Ped(1, 2, default); held.Flags |= PedDataFlags.IsAttached | PedDataFlags.IsAlly | PedDataFlags.IsSharingSeat; held.Attachment = at;
            held = RoundTrip(held, peer);
            var loaded = Veh(1, 2, default); loaded.Flags |= VehicleDataFlags.IsAttached; loaded.Attachment = at;
            loaded = RoundTrip(loaded, peer);
            Check(held.Attachment.ParentID == 44 && held.Attachment.Offset.Z == 3 && held.Flags.HasPedFlag(PedDataFlags.IsAlly) && held.ModelHash == 77
                && loaded.Attachment.ParentID == 44 && loaded.Attachment.Rotation.W == 1 && loaded.LicensePlate == "TEST", "people and vehicles fixed to something");
            var v = RoundTrip(Veh(1, 2, new Vector3(1, 2, 3)), peer);
            Check(v.Flags.HasVehFlag(VehicleDataFlags.IsScripted) && v.Flags.HasVehFlag(VehicleDataFlags.Repaired) && v.LicensePlate == "TEST" && v.Mods[1] == 2, "vehicle, incl. new flag");
            var d = RoundTrip(new Packets.DoorSync { SenderID = 5, ModelHash = -6, Rest = new Vector3(1, 2, 3), Position = new Vector3(7, 8, 9), Rotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.4f) }, peer);
            Check(d.SenderID == 5 && d.ModelHash == -6 && d.Position.Y == 8 && d.Rest.Z == 3 && d.Rotation.W == 0.4f, "door");
            // The game reuses packet objects, so a clean car must overwrite a wrecked one's state
            var wreck = Veh(1, 2, default); wreck.DamageModel = new VehicleDamageModel { BrokenDoors = 3 }; wreck.BodyHealth = 5; wreck.Dents = Enumerable.Repeat((byte)9, SyncRules.DentPoints.Length).ToArray();
            var reused = RoundTrip(wreck, peer);
            Check(reused.DamageModel.BrokenDoors == 3 && reused.BodyHealth == 5 && reused.Dents.All(x => x == 9), "vehicle damage");
            RoundTrip(Veh(3, 2, default), peer, reused);
            Check(reused.DamageModel.BrokenDoors == 0 && reused.BodyHealth == 1000 && reused.Dents.All(x => x == 0), "clean car doesn't inherit the previous car's damage");
            var many = Enumerable.Range(0, 40).Select(x => new StoryMarker { Position = new Vector3(x, 2, 3), Color = (byte)x, IsPoint = x % 2 == 0, Sprite = (ushort)(300 + x), EntityID = -x, Route = x == 5 }).ToList();
            var st = RoundTrip(new Packets.StoryState { SenderID = 9, InMission = true, Character = -7, Wanted = 4, Markers = many }, peer);
            Check(st.SenderID == 9 && st.InMission && !st.Switching && st.Character == -7 && st.Markers.Count == Packets.StoryState.MaxMarkers && st.Markers[3].Color == 3 && !st.Markers[3].IsPoint && st.Markers[4].IsPoint
                && st.Wanted == 4 && st.Markers[3].Sprite == 303 && st.Markers[3].EntityID == -3 && !st.Markers[3].Route && st.Markers[5].Route, "story state, markers capped");
            var active = StoryWorld.MapPieces.Select((x, i) => i % 3 == 0).ToArray();
            var ws = RoundTrip(new Packets.WorldState { SenderID = 9, MapPieces = StoryWorld.Pack(active), Stages = new byte[] { 1, 5 }, OpenDoors = new byte[] { 7 }, Interiors = new byte[] { 1, 3 }, Sets = new byte[] { 2, 1, 0 } }, peer);
            Check(ws.OpenDoors[0] == 7 && ws.Interiors[1] == 3 && ws.Sets.SequenceEqual(new byte[] { 2, 1, 0 }), "doors and rooms");
            Check(ws.SenderID == 9 && ws.Stages.SequenceEqual(new byte[] { 1, 5 }) && active.Select((x, i) => StoryWorld.IsActive(ws.MapPieces, i) == x).All(x => x), "world state");
            var ac = RoundTrip(new Packets.StoryAction { SenderID = 1, TargetID = 2, Action = StoryActionType.WantsSwitch, Position = new Vector3(4, 5, 6) }, peer);
            Check(ac.SenderID == 1 && ac.TargetID == 2 && ac.Action == StoryActionType.WantsSwitch && ac.Position.Z == 6, "story action");
            var e = RoundTrip(new Packets.EntityRemoved { ID = 5, OwnerID = 6 }, peer);
            Check(e.ID == 5 && e.OwnerID == 6, "entity removed");
        }

        private static void Relay(double loss)
        {
            int serverPort = FreePort(), proxyPort = FreePort();
            var server = new RageCoop.Server.Server(new RageCoop.Server.Settings { Port = serverPort, AnnounceSelf = false, AutoUpdate = false, WelcomeMessage = "", LogLevel = 3 }, new Logger { LogPath = "server.log", UseConsole = false });
            server.Start();
            using var proxy = new LossyProxy(proxyPort, serverPort);
            var a = new FakeClient("Host", 1001, proxyPort);
            var b = new FakeClient("Guest", 1002, proxyPort);
            Check(a.WaitConnected() && b.WaitConnected(), "both players connect");
            var old = new FakeClient("Old", 1003, proxyPort, "1.5.12.15");
            Thread.Sleep(1500);
            Check(!old.Connected, "a player with the old mod version is refused");
            old.Dispose();

            var at = new Vector3(10, 10, 10);
            // Everybody's entities reach the others
            proxy.Loss = 0;
            for (int r = 0; r < 5; r++)
            {
                for (int i = 0; i < 40; i++) { a.Send(Ped(2000 + i, 1001, at), ConnectionChannel.PedSync); a.Send(Veh(3000 + i, 1001, at), ConnectionChannel.VehicleSync); }
                Thread.Sleep(50);
            }
            Thread.Sleep(300);
            Check(b.Seen.Count(x => x.Key >= 2000 && x.Key < 2040) == 40 && b.Seen.Count(x => x.Key >= 3000 && x.Key < 3040) == 40, "all 40 NPCs and 40 vehicles arrive");

            // Permanent changes survive loss, in order
            proxy.Loss = loss;
            for (int i = 0; i < 100; i++)
            {
                a.Send(new Packets.EntityRemoved { ID = 5000 + i, OwnerID = 1001 }, ConnectionChannel.SyncEvents, true);
                a.Send(new Packets.PedKilled { VictimID = 6000 + i }, ConnectionChannel.SyncEvents, true);
                a.Send(new Packets.DoorSync { SenderID = 1001, ModelHash = i }, ConnectionChannel.SyncEvents, true);
                a.Send(new Packets.StoryState { SenderID = 1001, Character = i }, ConnectionChannel.SyncEvents, true);
                a.Send(new Packets.WorldState { SenderID = i }, ConnectionChannel.SyncEvents, true);
                Thread.Sleep(5);
            }
            Wait(() => b.Removed.Count == 100 && b.Killed.Count == 100 && b.Doors.Count == 100 && b.Story.Count == 100 && b.World.Count == 100);
            Check(b.Removed.SequenceEqual(Enumerable.Range(5000, 100)), $"100/100 removals ({b.Removed.Count})");
            Check(b.Killed.SequenceEqual(Enumerable.Range(6000, 100)), $"100/100 kills ({b.Killed.Count})");
            Check(b.Doors.SequenceEqual(Enumerable.Range(0, 100).Select(x => (float)x)), $"100/100 door states in order ({b.Doors.Count})");
            Check(b.Story.SequenceEqual(Enumerable.Range(0, 100)), $"100/100 story states in order ({b.Story.Count})");
            Check(b.World.SequenceEqual(Enumerable.Range(0, 100)), $"100/100 world states in order ({b.World.Count})");
            Check(a.Doors.Count == 0 && a.Removed.Count == 0, "events aren't echoed to the sender");

            // Both grab the same vehicles at the same moment
            for (int i = 0; i < 100; i++)
            {
                a.Owner[7000 + i] = 1001; b.Owner[7000 + i] = 1002;
                a.Send(new Packets.OwnerChanged { ID = 7000 + i, NewOwnerID = 1001 }, ConnectionChannel.SyncEvents, true);
                b.Send(new Packets.OwnerChanged { ID = 7000 + i, NewOwnerID = 1002 }, ConnectionChannel.SyncEvents, true);
            }
            Wait(() => a.OwnerEvents >= 200 && b.OwnerEvents >= 200);
            int same = Enumerable.Range(7000, 100).Count(i => a.Owner[i] == b.Owner[i]);
            Check(same == 100, $"simultaneous claims: both agree on the owner of {same}/100 vehicles");

            proxy.Loss = 0;
            a.Dispose(); b.Dispose();
            server.Stop();
        }

        private static void Wait(Func<bool> done) { for (int i = 0; i < 300 && !done(); i++) { Thread.Sleep(50); } }
        private static int FreePort() { using var u = new UdpClient(0); return ((IPEndPoint)u.Client.LocalEndPoint).Port; }
    }

    internal class FakeClient : IDisposable
    {
        private readonly NetPeer _peer;
        private NetConnection _con;
        private readonly RageCoop.Client.Security _sec = new RageCoop.Client.Security(null);
        private readonly Thread _thread;
        private volatile bool _stop;
        private readonly string _name, _version;
        private readonly int _id;
        private readonly IPEndPoint _server;
        public bool Connected => _con?.Status == NetConnectionStatus.Connected;
        public readonly ConcurrentDictionary<int, int> Seen = new();
        public readonly ConcurrentDictionary<int, int> Owner = new();
        public readonly List<int> Removed = new(), Killed = new();
        public readonly List<float> Doors = new();
        public readonly List<int> Story = new();
        public readonly List<int> World = new();
        public volatile int OwnerEvents;

        public FakeClient(string name, int id, int port, string version = null)
        {
            _name = name; _id = id; _version = version; _server = new IPEndPoint(IPAddress.Loopback, port);
            var c = new NetPeerConfiguration("623c92c287cc392406e7aaaac1c0f3b0") { AcceptIncomingConnections = true };
            c.EnableMessageType(NetIncomingMessageType.UnconnectedData);
            _peer = new NetPeer(c); _peer.Start(); _sec.Regen();
            _thread = new Thread(Loop); _thread.Start();
            var m = _peer.CreateMessage(); new Packets.PublicKeyRequest().Pack(m); _peer.SendUnconnectedMessage(m, _server);
        }
        public bool WaitConnected() { for (int i = 0; i < 100 && !Connected; i++) { Thread.Sleep(100); } return Connected; }
        public void Send(Packet p, ConnectionChannel ch, bool reliable = false)
        {
            var m = _peer.CreateMessage(); p.Pack(m);
            _peer.SendMessage(m, _con, reliable ? NetDeliveryMethod.ReliableOrdered : NetDeliveryMethod.UnreliableSequenced, (int)ch);
        }
        private void Loop()
        {
            while (!_stop)
            {
                var m = _peer.WaitMessage(50);
                if (m == null) { continue; }
                if (m.MessageType == NetIncomingMessageType.UnconnectedData && (PacketType)m.ReadByte() == PacketType.PublicKeyResponse)
                {
                    var k = m.GetPacket<Packets.PublicKeyResponse>();
                    _sec.SetServerPublicKey(k.Modulus, k.Exponent);
                    var h = new Packets.Handshake { PedID = _id, Username = _name, ModVersion = _version ?? RageCoop.Server.Server.Version.ToString(), PasswordEncrypted = _sec.Encrypt("".GetBytes()), InternalEndPoint = new IPEndPoint(IPAddress.Loopback, 1) };
                    _sec.GetSymmetricKeysCrypted(out h.AesKeyCrypted, out h.AesIVCrypted);
                    var o = _peer.CreateMessage(); h.Pack(o); _con = _peer.Connect(_server, o);
                }
                else if (m.MessageType == NetIncomingMessageType.Data)
                {
                    switch ((PacketType)m.ReadByte())
                    {
                        case PacketType.PedSync: Seen[m.GetPacket<Packets.PedSync>().ID] = 1; break;
                        case PacketType.VehicleSync: Seen[m.GetPacket<Packets.VehicleSync>().ID] = 1; break;
                        case PacketType.EntityRemoved: Removed.Add(m.GetPacket<Packets.EntityRemoved>().ID); break;
                        case PacketType.PedKilled: Killed.Add(m.GetPacket<Packets.PedKilled>().VictimID); break;
                        case PacketType.DoorSync: Doors.Add(m.GetPacket<Packets.DoorSync>().ModelHash); break;
                        case PacketType.WorldState: World.Add(m.GetPacket<Packets.WorldState>().SenderID); break;
                        case PacketType.StoryState: Story.Add(m.GetPacket<Packets.StoryState>().Character); break;
                        case PacketType.OwnerChanged: var c = m.GetPacket<Packets.OwnerChanged>(); Owner[c.ID] = c.NewOwnerID; OwnerEvents++; break;
                    }
                }
                _peer.Recycle(m);
            }
        }
        public void Dispose() { _stop = true; _thread.Join(); _peer.Shutdown("bye"); Thread.Sleep(100); }
    }

    /// <summary>UDP proxy that drops a share of the packets in both directions.</summary>
    internal class LossyProxy : IDisposable
    {
        public double Loss;
        private readonly UdpClient _front;
        private readonly IPEndPoint _server;
        private readonly ConcurrentDictionary<IPEndPoint, UdpClient> _backs = new();
        private volatile bool _stop;
        public LossyProxy(int port, int serverPort)
        {
            _server = new IPEndPoint(IPAddress.Loopback, serverPort);
            _front = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            new Thread(() => Pump(_front, (d, from) => _backs.GetOrAdd(from, NewBack).Send(d, d.Length, _server))) { IsBackground = true }.Start();
        }
        private UdpClient NewBack(IPEndPoint client)
        {
            var b = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            new Thread(() => Pump(b, (d, _) => _front.Send(d, d.Length, client))) { IsBackground = true }.Start();
            return b;
        }
        private void Pump(UdpClient u, Action<byte[], IPEndPoint> send)
        {
            var rnd = new Random(7);
            while (!_stop)
            {
                try { var from = new IPEndPoint(IPAddress.Any, 0); var d = u.Receive(ref from); if (rnd.NextDouble() >= Loss) { send(d, from); } }
                catch (Exception) { if (_stop) { return; } }
            }
        }
        public void Dispose() { _stop = true; _front.Dispose(); foreach (var b in _backs.Values) { b.Dispose(); } }
    }
}
