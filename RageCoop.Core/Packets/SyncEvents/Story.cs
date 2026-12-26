using Lidgren.Network;
using GTA.Math;
using System;
using System.Collections.Generic;

namespace RageCoop.Core
{
    internal enum StoryActionType : byte
    {
        /// <summary>A helper stands at an objective and wants it done. Answered with one of the next two.</summary>
        CompleteObjective = 0,
        Done = 1,
        Refused = 2,
        /// <summary>A helper asks the leader to switch characters.</summary>
        WantsSwitch = 3,
    }

    internal partial class Packets
    {
        /// <summary>What the leader's story is up to.</summary>
        internal class StoryState : Packet
        {
            public const int MaxMarkers = 32;
            public override PacketType Type => PacketType.StoryState;
            public int SenderID { get; set; }
            public bool InMission { get; set; }
            public bool Switching { get; set; }
            public int Character { get; set; }
            /// <summary>The leader's stars.</summary>
            public byte Wanted { get; set; }
            public List<StoryMarker> Markers { get; set; } = new List<StoryMarker>();

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write((byte)((InMission ? 1 : 0) | (Switching ? 2 : 0)));
                m.Write(Character);
                m.Write(Wanted);
                var count = Math.Min(Markers.Count, MaxMarkers);
                m.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    m.Write(Markers[i].Position);
                    m.Write(Markers[i].Color);
                    m.Write(Markers[i].Sprite);
                    m.Write(Markers[i].EntityID);
                    m.Write((byte)((Markers[i].IsPoint ? 1 : 0) | (Markers[i].Route ? 2 : 0)));
                }
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                var flags = m.ReadByte();
                InMission = (flags & 1) != 0;
                Switching = (flags & 2) != 0;
                Character = m.ReadInt32();
                Wanted = m.ReadByte();
                Markers = new List<StoryMarker>();
                var count = Math.Min((int)m.ReadByte(), MaxMarkers);
                for (int i = 0; i < count; i++)
                {
                    var marker = new StoryMarker { Position = m.ReadVector3(), Color = m.ReadByte(), Sprite = m.ReadUInt16(), EntityID = m.ReadInt32() };
                    var kind = m.ReadByte();
                    marker.IsPoint = (kind & 1) != 0;
                    marker.Route = (kind & 2) != 0;
                    Markers.Add(marker);
                }
            }
        }

        /// <summary>What the leader's missions did to the world. See <see cref="Core.StoryWorld"/> for the lists.</summary>
        internal class WorldState : Packet
        {
            public override PacketType Type => PacketType.WorldState;
            public int SenderID { get; set; }
            public byte[] MapPieces { get; set; } = new byte[0];
            /// <summary>One <see cref="BreakStage"/> per breakable.</summary>
            public byte[] Stages { get; set; } = new byte[0];
            /// <summary>Which of <see cref="StoryBuildings.Doors"/> aren't locked.</summary>
            public byte[] OpenDoors { get; set; } = new byte[0];
            /// <summary>One <see cref="InteriorState"/> per interior.</summary>
            public byte[] Interiors { get; set; } = new byte[0];
            /// <summary>One <see cref="SetState"/> per set of all <see cref="StoryBuildings.Furnished"/>, in order.</summary>
            public byte[] Sets { get; set; } = new byte[0];

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write((byte)MapPieces.Length);
                m.Write(MapPieces);
                m.Write((byte)Stages.Length);
                m.Write(Stages);
                foreach (var list in new[] { OpenDoors, Interiors, Sets }) { m.Write((byte)list.Length); m.Write(list); }
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                MapPieces = m.ReadBytes(m.ReadByte());
                Stages = m.ReadBytes(m.ReadByte());
                OpenDoors = m.ReadBytes(m.ReadByte());
                Interiors = m.ReadBytes(m.ReadByte());
                Sets = m.ReadBytes(m.ReadByte());
            }
        }

        internal class StoryAction : Packet
        {
            public override PacketType Type => PacketType.StoryAction;
            public int SenderID { get; set; }
            public int TargetID { get; set; }
            public StoryActionType Action { get; set; }
            public Vector3 Position { get; set; }

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write(TargetID);
                m.Write((byte)Action);
                m.Write(Position);
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                TargetID = m.ReadInt32();
                Action = (StoryActionType)m.ReadByte();
                Position = m.ReadVector3();
            }
        }
    }
}
