using System;

namespace LiteNetLib.Utils
{
    // RFC4330 SNTP requests and replies share this structure; the populated fields differ.
    // Properties access Bytes except DestinationTimestamp, which is set locally after receipt and is absent from the wire packet.
    // Copied from https://guerrillantp.machinezoo.com/ (GuerrillaNtp project)
    // with permission from Robert Vazan (@robertvazan) under MIT license, see https://github.com/RevenantX/LiteNetLib/pull/236
    public class NtpPacket
    {
        private static readonly DateTime Epoch = new DateTime(1900, 1, 1);

        // RFC4330 packet, at least 48 bytes. All fields except DestinationTimestamp share this buffer.
        public byte[] Bytes { get; }

        // Server-provided leap warning; defaults to NoWarning. AlarmCondition means its clock is unsynchronized.
        public NtpLeapIndicator LeapIndicator => (NtpLeapIndicator)((Bytes[0] & 0xC0) >> 6);

        // Client requests use version 4; servers normally reply with the same version.
        public int VersionNumber
        {
            get => (Bytes[0] & 0x38) >> 3;
            private set => Bytes[0] = (byte)((Bytes[0] & ~0x38) | value << 3);
        }

        // New packets default to Client mode; server replies should use Server.
        public NtpMode Mode
        {
            get => (NtpMode)(Bytes[0] & 0x07);
            private set => Bytes[0] = (byte)((Bytes[0] & ~0x07) | (int)value);
        }

        // Set by server replies: 1 means directly connected to reference-clock hardware; each downstream hop adds 1.
        // 0 is Kiss-o'-Death, with its code in ReferenceId.
        public int Stratum => Bytes[1];

        // Polling interval in log2 seconds: 4 means 16 seconds.
        public int Poll => Bytes[2];

        // Clock precision in log2 seconds: -20 is about one microsecond.
        public int Precision => (sbyte)Bytes[3];

        // Round-trip delay from this server to its reference clock; normally positive and below one second.
        public TimeSpan RootDelay => GetTimeSpan32(4);

        // Estimated error in the time reported by this server; normally positive and below one second.
        public TimeSpan RootDispersion => GetTimeSpan32(8);

        // Stratum 1: reference hardware ID. Stratum 2+: upstream IPv4 address or hashed IPv6 address.
        // Stratum 0: Kiss-o'-Death code requesting that the client stop queries.
        public uint ReferenceId => GetUInt32BE(12);

        // Last server clock correction, or null. This can lag by minutes; do not use it to synchronize.
        public DateTime? ReferenceTimestamp => GetDateTime64(16);

        // Null in requests. Replies copy the request TransmitTimestamp here.
        public DateTime? OriginTimestamp => GetDateTime64(24);

        // Server reception time; null in requests.
        public DateTime? ReceiveTimestamp => GetDateTime64(32);

        // Transmission time must be non-null in requests and replies; defaults to DateTime.UtcNow.
        public DateTime? TransmitTimestamp { get { return GetDateTime64(40); } private set { SetDateTime64(40, value); } }

        // Local response reception time. Set on receipt; absent from the wire packet and null in requests.
        public DateTime? DestinationTimestamp { get; private set; }

        // Round-trip transit time, excluding server processing: (Receive - Origin) + (Destination - Transmit).
        // Throws for request packets because their timestamps are incomplete.
        public TimeSpan RoundTripTime
        {
            get
            {
                CheckTimestamps();
                return (ReceiveTimestamp.Value - OriginTimestamp.Value) + (DestinationTimestamp.Value - TransmitTimestamp.Value);
            }
        }

        // Add this to local time to obtain server time: ((Receive - Origin) - (Destination - Transmit)) / 2.
        // Throws for request packets because their timestamps are incomplete.
        public TimeSpan CorrectionOffset
        {
            get
            {
                CheckTimestamps();
                return TimeSpan.FromTicks(((ReceiveTimestamp.Value - OriginTimestamp.Value) - (DestinationTimestamp.Value - TransmitTimestamp.Value)).Ticks / 2);
            }
        }

        public NtpPacket() : this(new byte[48])
        {
            Mode = NtpMode.Client;
            VersionNumber = 4;
            TransmitTimestamp = DateTime.UtcNow;
        }

        internal NtpPacket(byte[] bytes)
        {
            if (bytes.Length < 48)
                throw new ArgumentException("SNTP reply packet must be at least 48 bytes long.", "bytes");
            Bytes = bytes;
        }

        // destinationTimestamp must be UTC reception time.
        public static NtpPacket FromServerResponse(byte[] bytes, DateTime destinationTimestamp)
        {
            return new NtpPacket(bytes) { DestinationTimestamp = destinationTimestamp };
        }

        internal void ValidateRequest()
        {
            if (Mode != NtpMode.Client)
                throw new InvalidOperationException("This is not a request SNTP packet.");
            if (VersionNumber == 0)
                throw new InvalidOperationException("Protocol version of the request is not specified.");
            if (TransmitTimestamp == null)
                throw new InvalidOperationException("TransmitTimestamp must be set in request packet.");
        }

        internal void ValidateReply()
        {
            if (Mode != NtpMode.Server)
                throw new InvalidOperationException("This is not a reply SNTP packet.");
            if (VersionNumber == 0)
                throw new InvalidOperationException("Protocol version of the reply is not specified.");
            if (Stratum == 0)
                throw new InvalidOperationException(string.Format("Received Kiss-o'-Death SNTP packet with code 0x{0:x}.", ReferenceId));
            if (LeapIndicator == NtpLeapIndicator.AlarmCondition)
                throw new InvalidOperationException("SNTP server has unsynchronized clock.");
            CheckTimestamps();
        }

        private void CheckTimestamps()
        {
            if (OriginTimestamp == null)
                throw new InvalidOperationException("Origin timestamp is missing.");
            if (ReceiveTimestamp == null)
                throw new InvalidOperationException("Receive timestamp is missing.");
            if (TransmitTimestamp == null)
                throw new InvalidOperationException("Transmit timestamp is missing.");
            if (DestinationTimestamp == null)
                throw new InvalidOperationException("Destination timestamp is missing.");
        }

        private DateTime? GetDateTime64(int offset)
        {
            var field = GetUInt64BE(offset);
            if (field == 0)
                return null;
            return new DateTime(Epoch.Ticks + Convert.ToInt64(field * (1.0 / (1L << 32) * 10000000.0)));
        }

        private void SetDateTime64(int offset, DateTime? value)
        {
            SetUInt64BE(offset, value == null ? 0 : Convert.ToUInt64((value.Value.Ticks - Epoch.Ticks) * (0.0000001 * (1L << 32))));
        }

        private TimeSpan GetTimeSpan32(int offset)
        {
            return TimeSpan.FromSeconds(GetInt32BE(offset) / (double)(1 << 16));
        }

        private ulong GetUInt64BE(int offset)
        {
            return SwapEndianness(BitConverter.ToUInt64(Bytes, offset));
        }

        private void SetUInt64BE(int offset, ulong value)
        {
            FastBitConverter.GetBytes(Bytes, offset, SwapEndianness(value));
        }

        private int GetInt32BE(int offset)
        {
            return (int)GetUInt32BE(offset);
        }

        private uint GetUInt32BE(int offset)
        {
            return SwapEndianness(BitConverter.ToUInt32(Bytes, offset));
        }

        private static uint SwapEndianness(uint x)
        {
            return ((x & 0xff) << 24) | ((x & 0xff00) << 8) | ((x & 0xff0000) >> 8) | ((x & 0xff000000) >> 24);
        }

        private static ulong SwapEndianness(ulong x)
        {
            return ((ulong)SwapEndianness((uint)x) << 32) | SwapEndianness((uint)(x >> 32));
        }
    }

    public enum NtpLeapIndicator
    {
        NoWarning,

        LastMinuteHas61Seconds,

        LastMinuteHas59Seconds,

        // Server clock is unsynchronized; returned time is unreliable.
        AlarmCondition
    }

    public enum NtpMode
    {
        Client = 3,

        Server = 4,
    }
}
