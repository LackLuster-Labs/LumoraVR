using System;
using System.Collections.Generic;
using System.Threading;
using LiteNetLib.Utils;

namespace LiteNetLib
{
    internal sealed class MergedPacketUserData
    {
        public readonly object[] Items;

        public MergedPacketUserData(object[] items)
        {
            Items = items;
        }
    }

    internal sealed class ReliableChannel : BaseChannel
    {
        [ThreadStatic]
        private static List<object> _mergedPacketUserDataList;
        private const int MergeHeaderSize = 2;
        private const int MergeSizeThreshold = 20;

        private struct PendingPacket
        {
            private NetPacket _packet;
            private long _timeStamp;
            private bool _isSent;
            private bool _resent;

            public override string ToString() => _packet == null ? "Empty" : _packet.Sequence.ToString();

            public void Init(NetPacket packet)
            {
                _packet = packet;
                _isSent = false;
                _resent = false;
            }

            // Returns true while a packet remains pending, even when it was not resent.
            public bool TrySend(long currentTime, LiteNetPeer peer)
            {
                if (_packet == null)
                    return false;

                if (_isSent) 
                {
                    double resendDelay = peer.ResendDelay * TimeSpan.TicksPerMillisecond;
                    double packetHoldTime = currentTime - _timeStamp;
                    if (packetHoldTime < resendDelay)
                        return true;
                    NetDebug.Write($"[RC]Resend: {packetHoldTime} > {resendDelay}");
                    _resent = true;
                }
                _timeStamp = currentTime;
                _isSent = true;
                peer.SendUserData(_packet);
                return true;
            }

            public bool IsEmpty => _packet == null;

            public int Size => _packet?.Size ?? 0;

            // ticks from its one send to now, -1 once resent since the ack may be for either copy
            public long TripTicks(long now) => _packet == null || !_isSent || _resent ? -1 : now - _timeStamp;

            public bool Clear(LiteNetPeer peer)
            {
                if (_packet != null)
                {
                    peer.RecycleAndDeliver(_packet);
                    _packet = null;
                    return true;
                }
                return false;
            }
        }

        private readonly NetPacket _outgoingAcks;            
        private readonly PendingPacket[] _pendingPackets;    //for unacked packets and duplicates
        private readonly NetPacket[] _receivedPackets;       //for order
        private readonly bool[] _earlyReceived;              //for unordered

        private int _localSeqence;
        private int _remoteSequence;
        private int _localWindowStart;
        private int _remoteWindowStart;

        private bool _mustSendAcks;

        private readonly DeliveryMethod _deliveryMethod;
        private readonly bool _ordered;
        private readonly int _windowSize;
        // most this end keeps unacked, at most the window. fewer in flight looks the same from the far end so the
        // wire stays as it is -xlinka
        private int _sendWindow;
        // bytes the far end has acked, what the link really carried for a sender sizing its window, and the round trip
        // of what was acked, a queue on the way shows as it growing
        private long _ackedBytes;
        private long _tripTicks;
        private long _trips;
        private const int BitsInByte = 8;
        private readonly byte _id;

        public ReliableChannel(LiteNetPeer peer, bool ordered, byte id, int windowSize = NetConstants.DefaultWindowSize) : base(peer)
        {
            _id = id;
            _windowSize = windowSize;
            _sendWindow = windowSize;
            _ordered = ordered;
            _pendingPackets = new PendingPacket[_windowSize];
            for (int i = 0; i < _pendingPackets.Length; i++)
                _pendingPackets[i] = new PendingPacket();

            if (_ordered)
            {
                _deliveryMethod = DeliveryMethod.ReliableOrdered;
                _receivedPackets = new NetPacket[_windowSize];
            }
            else
            {
                _deliveryMethod = DeliveryMethod.ReliableUnordered;
                _earlyReceived = new bool[_windowSize];
            }

            _localWindowStart = 0;
            _localSeqence = 0;
            _remoteSequence = 0;
            _remoteWindowStart = 0;
            _outgoingAcks = new NetPacket(PacketProperty.Ack, (_windowSize - 1) / BitsInByte + 2) {ChannelId = id};
        }

        public void LimitSendWindow(int packets) =>
            Volatile.Write(ref _sendWindow, Math.Clamp(packets, 1, _windowSize));

        public long AckedBytes => Interlocked.Read(ref _ackedBytes);

        public long TripTicks => Interlocked.Read(ref _tripTicks);

        public long Trips => Interlocked.Read(ref _trips);

        private NetPacket GetNextOutgoingPacket()
        {
            int maxPayloadSize = Peer.Mtu - NetConstants.ChanneledHeaderSize;
            NetPacket mergedPacket = null;
            int mergePos = 0;

            List<object> userDataList = null;

            while (OutgoingQueue.Count > 0)
            {
                var packet = OutgoingQueue.Peek();
                if (packet.IsFragmented)
                    break;

                int payloadSize = packet.Size - NetConstants.ChanneledHeaderSize;
                int newSize = mergePos + MergeHeaderSize + payloadSize;
                if (newSize + MergeSizeThreshold > maxPayloadSize && mergePos > 0)
                    break;
                if (newSize > maxPayloadSize)
                    break;

                if (mergedPacket == null)
                {
                    mergedPacket = Peer.NetManager.PoolGetPacket(Peer.Mtu);
                    mergedPacket.Property = PacketProperty.ReliableMerged;
                    userDataList = _mergedPacketUserDataList;
                    if (userDataList == null)
                    {
                        userDataList = new List<object>();
                        _mergedPacketUserDataList = userDataList;
                    }
                    else
                    {
                        userDataList.Clear();
                    }
                }

                FastBitConverter.GetBytes(mergedPacket.RawData, NetConstants.ChanneledHeaderSize + mergePos, (ushort)payloadSize);
                Buffer.BlockCopy(packet.RawData, NetConstants.ChanneledHeaderSize, mergedPacket.RawData, NetConstants.ChanneledHeaderSize + mergePos + MergeHeaderSize, payloadSize);
                mergePos += payloadSize + MergeHeaderSize;

                if (packet.UserData != null)
                {
                    userDataList.Add(packet.UserData);
                    packet.UserData = null;
                }

                Peer.NetManager.PoolRecycle(OutgoingQueue.Dequeue());
            }

            if (mergedPacket == null)
                return OutgoingQueue.Dequeue();

            mergedPacket.Size = NetConstants.ChanneledHeaderSize + mergePos;
            if (userDataList.Count > 0)
                mergedPacket.UserData = new MergedPacketUserData(userDataList.ToArray());

            return mergedPacket;
        }

        private void ProcessIncomingPacket(NetPacket packet)
        {
            if (packet.Property == PacketProperty.ReliableMerged)
            {
                int pos = NetConstants.ChanneledHeaderSize;
                while (pos + MergeHeaderSize <= packet.Size)
                {
                    ushort size = BitConverter.ToUInt16(packet.RawData, pos);
                    pos += MergeHeaderSize;
                    if (size == 0 || pos + size > packet.Size)
                    {
                        NetDebug.Write("[RR]Merged packet corrupted");
                        break;
                    }

                    NetPacket mergedPacket = Peer.NetManager.PoolGetPacket(NetConstants.ChanneledHeaderSize + size);
                    mergedPacket.Property = PacketProperty.Channeled;
                    mergedPacket.ChannelId = packet.ChannelId;
                    Buffer.BlockCopy(packet.RawData, pos, mergedPacket.RawData, NetConstants.ChanneledHeaderSize, size);
                    pos += size;

                    Peer.AddReliablePacket(_deliveryMethod, mergedPacket);
                }
                Peer.NetManager.PoolRecycle(packet);
            }
            else
            {
                Peer.AddReliablePacket(_deliveryMethod, packet);
            }
        }

        private void ProcessAck(NetPacket packet)
        {
            if (packet.Size != _outgoingAcks.Size)
            {
                NetDebug.Write("[PA]Invalid acks packet size");
                return;
            }

            ushort ackWindowStart = packet.Sequence;
            int windowRel = NetUtils.RelativeSequenceNumber(_localWindowStart, ackWindowStart);
            if (ackWindowStart >= NetConstants.MaxSequence || windowRel < 0)
            {
                NetDebug.Write("[PA]Bad window start");
                return;
            }

            if (windowRel >= _windowSize)
            {
                NetDebug.Write("[PA]Old acks");
                return;
            }

            byte[] acksData = packet.RawData;
            long ackedAt = DateTime.UtcNow.Ticks;
            lock (_pendingPackets)
            {
                for (int pendingSeq = _localWindowStart;
                    pendingSeq != _localSeqence;
                    pendingSeq = (pendingSeq + 1) % NetConstants.MaxSequence)
                {
                    int rel = NetUtils.RelativeSequenceNumber(pendingSeq, ackWindowStart);
                    if (rel >= _windowSize)
                    {
                        break;
                    }

                    int pendingIdx = pendingSeq % _windowSize;
                    int currentByte = NetConstants.ChanneledHeaderSize + pendingIdx / BitsInByte;
                    int currentBit = pendingIdx % BitsInByte;
                    if ((acksData[currentByte] & (1 << currentBit)) == 0)
                    {
                        if (Peer.NetManager.EnableStatistics && !_pendingPackets[pendingIdx].IsEmpty)
                        {
                            Peer.Statistics.IncrementPacketLoss();
                            Peer.NetManager.Statistics.IncrementPacketLoss();
                        }

                        continue;
                    }

                    if (pendingSeq == _localWindowStart)
                    {
                        _localWindowStart = (_localWindowStart + 1) % NetConstants.MaxSequence;
                    }

                    int size = _pendingPackets[pendingIdx].Size;
                    long trip = _pendingPackets[pendingIdx].TripTicks(ackedAt);
                    if (_pendingPackets[pendingIdx].Clear(Peer))
                    {
                        Interlocked.Add(ref _ackedBytes, size);
                        if (trip >= 0)
                        {
                            Interlocked.Add(ref _tripTicks, trip);
                            Interlocked.Increment(ref _trips);
                        }
                        NetDebug.Write($"[PA]Removing reliableInOrder ack: {pendingSeq} - true");
                    }
                }
            }
        }

        public override bool SendNextPackets()
        {
            if (_mustSendAcks)
            {
                _mustSendAcks = false;
                NetDebug.Write("[RR]SendAcks");
                lock(_outgoingAcks)
                    Peer.SendUserData(_outgoingAcks);
            }

            long currentTime = DateTime.UtcNow.Ticks;
            bool hasPendingPackets = false;

            lock (_pendingPackets)
            {
                lock (OutgoingQueue)
                {
                    int sendWindow = Volatile.Read(ref _sendWindow);
                    while (OutgoingQueue.Count > 0)
                    {
                        int relate = NetUtils.RelativeSequenceNumber(_localSeqence, _localWindowStart);
                        if (relate >= sendWindow)
                            break;

                        var netPacket = GetNextOutgoingPacket();
                        netPacket.Sequence = (ushort) _localSeqence;
                        netPacket.ChannelId = _id;
                        _pendingPackets[_localSeqence % _windowSize].Init(netPacket);
                        _localSeqence = (_localSeqence + 1) % NetConstants.MaxSequence;
                    }
                }

                for (int pendingSeq = _localWindowStart; pendingSeq != _localSeqence; pendingSeq = (pendingSeq + 1) % NetConstants.MaxSequence)
                {
                    // TrySend mutates the array element; copying the struct loses its updated state.
                    if (_pendingPackets[pendingSeq % _windowSize].TrySend(currentTime, Peer))
                        hasPendingPackets = true;
                }
            }

            return hasPendingPackets || _mustSendAcks || OutgoingQueue.Count > 0;
        }

        public override bool ProcessPacket(NetPacket packet)
        {
            if (packet.Property == PacketProperty.Ack)
            {
                ProcessAck(packet);
                return false;
            }
            int seq = packet.Sequence;
            if (seq >= NetConstants.MaxSequence)
            {
                NetDebug.Write("[RR]Bad sequence");
                return false;
            }

            int relate = NetUtils.RelativeSequenceNumber(seq, _remoteWindowStart);
            int relateSeq = NetUtils.RelativeSequenceNumber(seq, _remoteSequence);

            if (relateSeq > _windowSize)
            {
                NetDebug.Write("[RR]Bad sequence");
                return false;
            }

            if (relate < 0)
            {
                //Too old packet doesn't ack
                NetDebug.Write("[RR]ReliableInOrder too old");
                return false;
            }
            if (relate >= _windowSize * 2)
            {
                NetDebug.Write("[RR]ReliableInOrder too new");
                return false;
            }

            int ackIdx;
            int ackByte;
            int ackBit;
            lock (_outgoingAcks)
            {
                if (relate >= _windowSize)
                {
                    int newWindowStart = (_remoteWindowStart + relate - _windowSize + 1) % NetConstants.MaxSequence;
                    _outgoingAcks.Sequence = (ushort) newWindowStart;

                    while (_remoteWindowStart != newWindowStart)
                    {
                        ackIdx = _remoteWindowStart % _windowSize;
                        ackByte = NetConstants.ChanneledHeaderSize + ackIdx / BitsInByte;
                        ackBit = ackIdx % BitsInByte;
                        _outgoingAcks.RawData[ackByte] &= (byte) ~(1 << ackBit);
                        _remoteWindowStart = (_remoteWindowStart + 1) % NetConstants.MaxSequence;
                    }
                }

                _mustSendAcks = true;

                ackIdx = seq % _windowSize;
                ackByte = NetConstants.ChanneledHeaderSize + ackIdx / BitsInByte;
                ackBit = ackIdx % BitsInByte;
                if ((_outgoingAcks.RawData[ackByte] & (1 << ackBit)) != 0)
                {
                    NetDebug.Write("[RR]ReliableInOrder duplicate");
                    //because _mustSendAcks == true
                    AddToPeerChannelSendQueue();
                    return false;
                }

                _outgoingAcks.RawData[ackByte] |= (byte) (1 << ackBit);
            }

            AddToPeerChannelSendQueue();

            if (seq == _remoteSequence)
            {
                NetDebug.Write("[RR]ReliableInOrder packet succes");
                ProcessIncomingPacket(packet);
                _remoteSequence = (_remoteSequence + 1) % NetConstants.MaxSequence;

                if (_ordered)
                {
                    NetPacket p;
                    while ((p = _receivedPackets[_remoteSequence % _windowSize]) != null)
                    {
                        _receivedPackets[_remoteSequence % _windowSize] = null;
                        ProcessIncomingPacket(p);
                        _remoteSequence = (_remoteSequence + 1) % NetConstants.MaxSequence;
                    }
                }
                else
                {
                    while (_earlyReceived[_remoteSequence % _windowSize])
                    {
                        _earlyReceived[_remoteSequence % _windowSize] = false;
                        _remoteSequence = (_remoteSequence + 1) % NetConstants.MaxSequence;
                    }
                }
                return true;
            }

            if (_ordered)
            {
                _receivedPackets[ackIdx] = packet;
            }
            else
            {
                _earlyReceived[ackIdx] = true;
                ProcessIncomingPacket(packet);
            }
            return true;
        }
    }
}
