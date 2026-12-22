using GTA.Math;
using Lidgren.Network;

namespace RageCoop.Core
{
    internal partial class Packets
    {
        /// <summary>
        /// State of a hinged world door. Doors have no network ID; model and hinge position identify them.
        /// </summary>
        internal class DoorSync : Packet
        {
            public override PacketType Type => PacketType.DoorSync;
            public int SenderID { get; set; }
            public int ModelHash { get; set; }
            public Vector3 Position { get; set; }
            public float Heading { get; set; }

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(SenderID);
                m.Write(ModelHash);
                m.Write(Position);
                m.Write(Heading);
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                SenderID = m.ReadInt32();
                ModelHash = m.ReadInt32();
                Position = m.ReadVector3();
                Heading = m.ReadFloat();
            }
        }
    }
}
