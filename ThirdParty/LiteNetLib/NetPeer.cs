using System;
using System.Collections.Concurrent;
using System.Net;
using System.Threading;
using LiteNetLib.Utils;

namespace LiteNetLib
{
    // Adds multiple delivery channels to LiteNetPeer.
    public class NetPeer : LiteNetPeer
    {
        private readonly ConcurrentQueue<BaseChannel> _channelSendQueue = new ConcurrentQueue<BaseChannel>();
        private readonly BaseChannel[] _channels;

        protected override int ChannelsCount => ((NetManager)NetManager).ChannelsCount;

        internal NetPeer(NetManager netManager, IPEndPoint remoteEndPoint, int id) : base(netManager, remoteEndPoint, id)
        {

        }

        internal NetPeer(NetManager netManager, IPEndPoint remoteEndPoint, int id, byte connectNum, ReadOnlySpan<byte> connectData) : base(netManager, remoteEndPoint, id, connectNum, connectData)
        {
            _channels = new BaseChannel[netManager.ChannelsCount * NetConstants.ChannelTypeCount];
        }

        internal NetPeer(NetManager netManager, ConnectionRequest request, int id) : base(netManager, request, id)
        {
            _channels = new BaseChannel[netManager.ChannelsCount * NetConstants.ChannelTypeCount];
        }

        // channelNumber must be in [0, ChannelsCount). Only ReliableOrdered and ReliableUnordered can fragment,
        // up to NetManager.MaxFragmentsCount. Other methods must fit within MTU minus their header.
        // Exceeding either size limit throws TooBigPacketException.
        public void Send(NetDataWriter dataWriter, byte channelNumber, DeliveryMethod deliveryMethod) =>
            SendInternal(dataWriter.AsReadOnlySpan(), channelNumber, deliveryMethod, null);

        // channelNumber must be in [0, ChannelsCount).
        // Throws ArgumentException unless deliveryMethod is ReliableOrdered or ReliableUnordered.
        // userData is returned in the delivery event.
        public void SendWithDeliveryEvent(byte[] data, byte channelNumber, DeliveryMethod deliveryMethod, object userData)
        {
            if (deliveryMethod != DeliveryMethod.ReliableOrdered && deliveryMethod != DeliveryMethod.ReliableUnordered)
                throw new ArgumentException("Delivery event will work only for ReliableOrdered/Unordered packets");
            SendInternal(new ReadOnlySpan<byte>(data, 0, data.Length), channelNumber, deliveryMethod, userData);
        }

        // channelNumber must be in [0, ChannelsCount).
        // Throws ArgumentException unless deliveryMethod is ReliableOrdered or ReliableUnordered.
        // userData is returned in the delivery event.
        public void SendWithDeliveryEvent(byte[] data, int start, int length, byte channelNumber, DeliveryMethod deliveryMethod, object userData)
        {
            if (deliveryMethod != DeliveryMethod.ReliableOrdered && deliveryMethod != DeliveryMethod.ReliableUnordered)
                throw new ArgumentException("Delivery event will work only for ReliableOrdered/Unordered packets");
            SendInternal(new ReadOnlySpan<byte>(data, start, length), channelNumber, deliveryMethod, userData);
        }

        // channelNumber must be in [0, ChannelsCount).
        // Throws ArgumentException unless deliveryMethod is ReliableOrdered or ReliableUnordered.
        // userData is returned in the delivery event.
        public void SendWithDeliveryEvent(NetDataWriter dataWriter, byte channelNumber, DeliveryMethod deliveryMethod, object userData)
        {
            if (deliveryMethod != DeliveryMethod.ReliableOrdered && deliveryMethod != DeliveryMethod.ReliableUnordered)
                throw new ArgumentException("Delivery event will work only for ReliableOrdered/Unordered packets");
            SendInternal(dataWriter.AsReadOnlySpan(), channelNumber, deliveryMethod, userData);
        }

        // channelNumber must be in [0, ChannelsCount).
        // Throws ArgumentException unless deliveryMethod is ReliableOrdered or ReliableUnordered.
        // userData is returned in the delivery event.
        public void SendWithDeliveryEvent(ReadOnlySpan<byte> data, byte channelNumber, DeliveryMethod deliveryMethod, object userData)
        {
            if (deliveryMethod != DeliveryMethod.ReliableOrdered && deliveryMethod != DeliveryMethod.ReliableUnordered)
                throw new ArgumentException("Delivery event will work only for ReliableOrdered/Unordered packets");
            SendInternal(data, channelNumber, deliveryMethod, userData);
        }

        // channelNumber must be in [0, ChannelsCount).
        // Write from UserDataOffset; payload capacity is MTU minus the header.
        public PooledPacket CreatePacketFromPool(DeliveryMethod deliveryMethod, byte channelNumber)
        {
            // Snapshot the MTU; another thread can change it.
            int mtu = Mtu;
            var packet = NetManager.PoolGetPacket(mtu);
            if (deliveryMethod == DeliveryMethod.Unreliable)
            {
                packet.Property = PacketProperty.Unreliable;
                return new PooledPacket(packet, mtu, 0);
            }
            else
            {
                packet.Property = PacketProperty.Channeled;
                return new PooledPacket(packet, mtu, (byte)(channelNumber * NetConstants.ChannelTypeCount + (byte)deliveryMethod));
            }
        }

        // channelNumber must be in [0, ChannelsCount). Only ReliableOrdered and ReliableUnordered can fragment,
        // up to NetManager.MaxFragmentsCount. Other methods must fit within MTU minus their header.
        // Exceeding either size limit throws TooBigPacketException.
        public void Send(byte[] data, byte channelNumber, DeliveryMethod deliveryMethod) =>
            SendInternal(new ReadOnlySpan<byte>(data, 0, data.Length), channelNumber, deliveryMethod, null);

        // channelNumber must be in [0, ChannelsCount). Only ReliableOrdered and ReliableUnordered can fragment,
        // up to NetManager.MaxFragmentsCount. Other methods must fit within MTU minus their header.
        // Exceeding either size limit throws TooBigPacketException.
        public void Send(ReadOnlySpan<byte> data, byte channelNumber, DeliveryMethod deliveryMethod) =>
            SendInternal(data, channelNumber, deliveryMethod, null);

        // channelNumber must be in [0, ChannelsCount). Only ReliableOrdered and ReliableUnordered can fragment,
        // up to NetManager.MaxFragmentsCount. Other methods must fit within MTU minus their header.
        // Exceeding either size limit throws TooBigPacketException.
        public void Send(byte[] data, int start, int length, byte channelNumber, DeliveryMethod deliveryMethod) =>
            SendInternal(new ReadOnlySpan<byte>(data, start, length), channelNumber, deliveryMethod, null);

        // channelNumber is 0-63; ordered selects ReliableOrdered instead of ReliableUnordered.
        public int GetPacketsCountInReliableQueue(byte channelNumber, bool ordered)
        {
            int idx = channelNumber * NetConstants.ChannelTypeCount +
                      (byte) (ordered ? DeliveryMethod.ReliableOrdered : DeliveryMethod.ReliableUnordered);
            return ((ReliableChannel)_channels[idx])?.PacketsInQueue ?? 0;
        }

        // packets a channel keeps unacked from here, both reliable kinds, never past the channels window. the rest
        // waits in its queue -xlinka
        public void LimitSendWindow(byte channelNumber, int packets)
        {
            if (_channels == null || (channelNumber + 1) * NetConstants.ChannelTypeCount > _channels.Length)
                return;
            int first = channelNumber * NetConstants.ChannelTypeCount;
            if (CreateChannel((byte)(first + (byte)DeliveryMethod.ReliableOrdered)) is ReliableChannel ordered)
                ordered.LimitSendWindow(packets);
            if (CreateChannel((byte)(first + (byte)DeliveryMethod.ReliableUnordered)) is ReliableChannel unordered)
                unordered.LimitSendWindow(packets);
        }

        // bytes of this channels reliable packets the far end has acked so far, both kinds
        public long GetAckedBytes(byte channelNumber)
        {
            if (_channels == null || (channelNumber + 1) * NetConstants.ChannelTypeCount > _channels.Length)
                return 0;
            int first = channelNumber * NetConstants.ChannelTypeCount;
            long acked = 0;
            if (_channels[first + (byte)DeliveryMethod.ReliableOrdered] is ReliableChannel ordered)
                acked += ordered.AckedBytes;
            if (_channels[first + (byte)DeliveryMethod.ReliableUnordered] is ReliableChannel unordered)
                acked += unordered.AckedBytes;
            return acked;
        }

        // summed round trip ticks and count of this channels acked packets that were sent once, both kinds
        public void GetAckTrips(byte channelNumber, out long ticks, out long count)
        {
            ticks = 0;
            count = 0;
            if (_channels == null || (channelNumber + 1) * NetConstants.ChannelTypeCount > _channels.Length)
                return;
            int first = channelNumber * NetConstants.ChannelTypeCount;
            if (_channels[first + (byte)DeliveryMethod.ReliableOrdered] is ReliableChannel ordered)
            {
                ticks += ordered.TripTicks;
                count += ordered.Trips;
            }
            if (_channels[first + (byte)DeliveryMethod.ReliableUnordered] is ReliableChannel unordered)
            {
                ticks += unordered.TripTicks;
                count += unordered.Trips;
            }
        }

        protected override void UpdateChannels()
        {
            if (_channelSendQueue.IsEmpty)
                return;

            int count = _channelSendQueue.Count;
            while (count-- > 0)
            {
                if (!_channelSendQueue.TryDequeue(out var channel))
                    break;
                if (channel.SendAndCheckQueue())
                {
                    _channelSendQueue.Enqueue(channel);
                }
            }
        }

        internal override void ProcessChanneled(NetPacket packet)
        {
            if (packet.ChannelId >= _channels.Length)
            {
                NetManager.PoolRecycle(packet);
                return;
            }
            var channel = _channels[packet.ChannelId] ?? (packet.Property == PacketProperty.Ack ? null : CreateChannel(packet.ChannelId));
            if (channel != null && !channel.ProcessPacket(packet))
                NetManager.PoolRecycle(packet);
        }

        internal override void AddToReliableChannelSendQueue(BaseChannel channel) =>
            _channelSendQueue.Enqueue(channel);

        internal override BaseChannel CreateChannel(byte idx)
        {
            var newChannel = _channels[idx];
            if (newChannel != null)
                return newChannel;
            int window = idx / NetConstants.ChannelTypeCount < ((NetManager)NetManager).WideChannels
                ? NetConstants.WideWindowSize
                : NetConstants.DefaultWindowSize;
            switch ((DeliveryMethod)(idx % NetConstants.ChannelTypeCount))
            {
                case DeliveryMethod.ReliableUnordered:
                    newChannel = new ReliableChannel(this, false, idx, window);
                    break;
                case DeliveryMethod.Sequenced:
                    newChannel = new SequencedChannel(this, false, idx);
                    break;
                case DeliveryMethod.ReliableOrdered:
                    newChannel = new ReliableChannel(this, true, idx, window);
                    break;
                case DeliveryMethod.ReliableSequenced:
                    newChannel = new SequencedChannel(this, true, idx);
                    break;
            }
            var prevChannel = Interlocked.CompareExchange(ref _channels[idx], newChannel, null);
            if (prevChannel != null)
                return prevChannel;

            return newChannel;
        }
    }
}
