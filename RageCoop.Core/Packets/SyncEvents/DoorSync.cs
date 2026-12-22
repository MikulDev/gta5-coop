using GTA.Math;
using Lidgren.Network;

namespace RageCoop.Core
{
    internal partial class Packets
    {
        /// <summary>
        /// State of a world door, gate or barrier. Doors have no network ID; model and resting place identify them.
        /// </summary>
        internal class DoorSync : Packet
        {
            public override PacketType Type => PacketType.DoorSync;
            public int SenderID { get; set; }
            public int ModelHash { get; set; }
            public Vector3 Rest { get; set; }
            public Vector3 Position { get; set; }
            public Quaternion Rotation { get; set; }

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write(ModelHash);
                m.Write(Rest);
                m.Write(Position);
                m.Write(Rotation);
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                ModelHash = m.ReadInt32();
                Rest = m.ReadVector3();
                Position = m.ReadVector3();
                Rotation = m.ReadQuaternion();
            }
        }
    }
}
