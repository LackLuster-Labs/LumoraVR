namespace LiteNetLib
{
    public enum DeliveryMethod : byte
    {
        // May drop, duplicate or reorder packets.
        Unreliable = 4,

        // Delivers each packet once; arrival order may differ.
        ReliableUnordered = 0,

        // May drop packets; delivers the rest once and in order.
        Sequenced = 1,

        // Delivers each packet once and in order.
        ReliableOrdered = 2,

        // Guarantees the last packet only, in order and without duplicates. Fragmentation is unsupported.
        ReliableSequenced = 3
    }

    public static class NetConstants
    {
        public const int DefaultWindowSize = 64;
        // in flight on a wide channel (NetManager.WideChannels). part of the wire: both ends hold the same, so a change
        // here goes out with a new ProtocolId -xlinka
        public const int WideWindowSize = 2048;
        public const int SocketBufferSize = 1024 * 1024; 
        public const int SocketTTL = 255;

        public const int HeaderSize = 1;
        public const int ChanneledHeaderSize = 4;
        public const int FragmentHeaderSize = 6;
        public const int FragmentedHeaderTotalSize = ChanneledHeaderSize + FragmentHeaderSize;
        public const ushort MaxSequence = 32768;
        public const ushort HalfMaxSequence = MaxSequence / 2;

        // Stock ProtocolId is 13. This value rejects peers whose acknowledgement windows differ. -xlinka
        internal const int ProtocolId = 1013;
        internal const int MaxUdpHeaderSize = 68;
        internal const int ChannelTypeCount = 4;
        internal const int FragmentedChannelsCount = 2;
        internal const int MaxFragmentsInWindow = DefaultWindowSize / 2;

        internal static readonly int[] PossibleMtu =
        {
            //576  - MaxUdpHeaderSize minimal (RFC 1191)
            1024,                    
            1232 - MaxUdpHeaderSize,
            1460 - MaxUdpHeaderSize, //google cloud
            1472 - MaxUdpHeaderSize, //VPN
            1492 - MaxUdpHeaderSize, //Ethernet with LLC and SNAP, PPPoE (RFC 1042)
            1500 - MaxUdpHeaderSize  //Ethernet II (RFC 1191)
        };

        public static readonly int InitialMtu = PossibleMtu[0];
        public static readonly int MaxPacketSize = PossibleMtu[PossibleMtu.Length - 1];
        public static readonly int MaxUnreliableDataSize = MaxPacketSize - HeaderSize;

        public const byte MaxConnectionNumber = 4;
    }
}
