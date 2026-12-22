using Lidgren.Network;

namespace RageCoop.Core
{
    internal partial class Packets
    {
        /// <summary>
        /// Tells the other players that an entity is gone, so they don't have to wait for it to time out.
        /// </summary>
        internal class EntityRemoved : Packet
        {
            public override PacketType Type => PacketType.EntityRemoved;
            public int ID { get; set; }

            /// <summary>Who owned the entity when it was removed. Receivers ignore removals from non-owners.</summary>
            public int OwnerID { get; set; }

            protected override void Serialize(NetOutgoingMessage m)
            {
                m.Write(ID);
                m.Write(OwnerID);
            }
            public override void Deserialize(NetIncomingMessage m)
            {
                ID = m.ReadInt32();
                OwnerID = m.ReadInt32();
            }
        }
    }
}
