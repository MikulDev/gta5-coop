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
            public List<StoryMarker> Markers { get; set; } = new List<StoryMarker>();

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write((byte)((InMission ? 1 : 0) | (Switching ? 2 : 0)));
                m.Write(Character);
                var count = Math.Min(Markers.Count, MaxMarkers);
                m.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    m.Write(Markers[i].Position);
                    m.Write(Markers[i].Color);
                    m.Write((byte)(Markers[i].IsPoint ? 1 : 0));
                }
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                var flags = m.ReadByte();
                InMission = (flags & 1) != 0;
                Switching = (flags & 2) != 0;
                Character = m.ReadInt32();
                Markers = new List<StoryMarker>();
                var count = Math.Min((int)m.ReadByte(), MaxMarkers);
                for (int i = 0; i < count; i++)
                {
                    Markers.Add(new StoryMarker { Position = m.ReadVector3(), Color = m.ReadByte(), IsPoint = m.ReadByte() != 0 });
                }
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
