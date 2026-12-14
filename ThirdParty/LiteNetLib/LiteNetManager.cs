#if UNITY_2018_3_OR_NEWER
#define UNITY_SOCKET_FIX
#endif
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using LiteNetLib.Layers;
using LiteNetLib.Utils;

namespace LiteNetLib
{
    // Supports client and server connections.
    public partial class LiteNetManager : IEnumerable<LiteNetPeer>
    {
        public struct NetPeerEnumerator<T> : IEnumerator<T> where T : LiteNetPeer
        {
            private readonly T _initialPeer;
            private T _p;

            public NetPeerEnumerator(T p)
            {
                _initialPeer = p;
                _p = null;
            }

            public void Dispose() { }

            public bool MoveNext()
            {
                _p = _p == null ? _initialPeer : (T)_p.NextPeer;
                return _p != null;
            }

            public void Reset() =>
                throw new NotSupportedException();

            public T Current => _p;
            object IEnumerator.Current => _p;
        }

        private struct IncomingData
        {
            public NetPacket Data;
            public IPEndPoint EndPoint;
            public DateTime TimeWhenGet;
        }
        private readonly List<IncomingData> _pingSimulationList = new List<IncomingData>();

#if DEBUG || SIMULATE_NETWORK
        private struct OutboundDelayedPacket
        {
            public byte[] Data;
            public int Start;
            public int Length;
            public IPEndPoint EndPoint;
            public DateTime TimeWhenSend;
        }
        private readonly List<OutboundDelayedPacket> _outboundSimulationList = new List<OutboundDelayedPacket>();
#endif

        private readonly Random _randomGenerator = new Random();
        private const int MinLatencyThreshold = 5;

        private Thread _logicThread;
        private bool _manualMode;
        private readonly AutoResetEvent _updateTriggerEvent = new AutoResetEvent(true);

        private NetEvent _pendingEventHead;
        private NetEvent _pendingEventTail;

        private NetEvent _netEventPoolHead;
        private readonly ILiteNetEventListener _netEventListener;

        private readonly Dictionary<IPEndPoint, ConnectionRequest> _requestsDict = new Dictionary<IPEndPoint, ConnectionRequest>();

        private long _connectedPeersCount;
        private readonly PacketLayerBase _extraPacketLayer;
        private int _lastPeerId;
        private ConcurrentQueue<int> _peerIds = new ConcurrentQueue<int>();

        private readonly object _eventLock = new object();
        private volatile bool _isRunning;

        // DEBUG or SIMULATE_NETWORK: marks packets held for simulated latency or dropped for simulated loss.
        private bool _dropPacket;

        public bool UnconnectedMessagesEnabled = false;

        public bool NatPunchEnabled = false;

        // Milliseconds between logic updates and sends. Thread.Sleep limits precision on Windows.
        // Use TriggerUpdate for more frequent sends.
        public int UpdateTime = 15;

        // Milliseconds between latency and connection checks.
        public int PingInterval = 1000;

        // Milliseconds without any packet, including keepalives, before disconnecting.
        public int DisconnectTimeout = 5000;

        // Requires DEBUG or SIMULATE_NETWORK.
        public bool SimulatePacketLoss = false;

        // Requires DEBUG or SIMULATE_NETWORK.
        public bool SimulateLatency = false;

        // Percent, 1-100, while packet-loss simulation is enabled.
        public int SimulationPacketLossChance = 10;

        // Round-trip milliseconds; half is applied in each direction.
        public int SimulationMinLatency = 30;

        // Round-trip milliseconds; half is applied in each direction.
        public int SimulationMaxLatency = 100;

        // Dispatches events immediately without PollEvents; callbacks can run on another thread.
        public bool UnsyncedEvents = false;

        // Dispatches receive events on the receive thread instead of during PollEvents.
        public bool UnsyncedReceiveEvent = false;

        // Dispatches delivery events on the receive thread instead of during PollEvents.
        public bool UnsyncedDeliveryEvent = false;

        public bool BroadcastReceiveEnabled = false;

        // Milliseconds between initial connection attempts.
        public int ReconnectDelay = 500;

        // Exhausting the attempts raises the disconnect event.
        public int MaxConnectAttempts = 10;

        public bool ReuseAddress = false;

        // Limits delivery to the local subnet.
        public bool DontRoute = false;

        public readonly NetStatistics Statistics = new NetStatistics();

        // Applies to this manager and all its peers.
        public bool EnableStatistics = false;

        // Reliable payload limit: fragment count * (MTU - reliable header size).
        public ushort MaxFragmentsCount = ushort.MaxValue;

        public NatPunchModule NatPunchModule => _natPunchModule.Value;

        private readonly Lazy<NatPunchModule> _natPunchModule;

        // True while the socket is listening and the update thread is running.
        public bool IsRunning => _isRunning;

        public int LocalPort { get; private set; }

        // Recycles NetPacketReader after the receive callback returns.
        public bool AutoRecycle;

        public bool IPv6Enabled = true;

        // Applies to new peers and disables MTU discovery.
        public int MtuOverride = 0;

        // Some routers break MTU discovery and can interrupt the connection.
        public bool MtuDiscovery = false;

        public LiteNetPeer FirstPeer => _headPeer;

        // Experimental direct socket calls for Windows/Linux, mainly for servers; reduces allocation overhead.
        public bool UseNativeSockets = false;

        // Disconnects on HostUnreachable or NetworkUnreachable.
        public bool DisconnectOnUnreachable = false;

        // Server-side only; permits a peer to change its IP address.
        public bool AllowPeerAddressChange = false;

        public int ConnectedPeersCount => (int)Interlocked.Read(ref _connectedPeersCount);

        public int ExtraPacketSizeForLayer => _extraPacketLayer?.ExtraPacketSizeForLayer ?? 0;

        // All connected managers must use the same extra packet layer.
#if UNITY_SOCKET_FIX
        public LiteNetManager(ILiteNetEventListener listener, PacketLayerBase extraPacketLayer = null, bool useSocketFix = true)
        {
            _useSocketFix = useSocketFix;
#else
        public LiteNetManager(ILiteNetEventListener listener, PacketLayerBase extraPacketLayer = null)
        {
#endif
            _netEventListener = listener;
            _natPunchModule = new Lazy<NatPunchModule>(() => new NatPunchModule(this));
            _extraPacketLayer = extraPacketLayer;
        }

        internal void ConnectionLatencyUpdated(LiteNetPeer fromPeer, int latency) =>
            CreateEvent(NetEvent.EType.ConnectionLatencyUpdated, fromPeer, latency: latency);

        internal void MessageDelivered(LiteNetPeer fromPeer, object userData) =>
            CreateEvent(NetEvent.EType.MessageDelivered, fromPeer, userData: userData);

        internal void DisconnectPeerForce(LiteNetPeer peer,
            DisconnectReason reason,
            SocketError socketErrorCode,
            NetPacket eventData) =>
            DisconnectPeer(peer, reason, socketErrorCode, true, null, 0, 0, eventData);

        private void DisconnectPeer(
            LiteNetPeer peer,
            DisconnectReason reason,
            SocketError socketErrorCode,
            bool force,
            byte[] data,
            int start,
            int count,
            NetPacket eventData)
        {
            var shutdownResult = peer.Shutdown(data, start, count, force);
            if (shutdownResult == ShutdownResult.None)
                return;
            if (shutdownResult == ShutdownResult.WasConnected)
                Interlocked.Decrement(ref _connectedPeersCount);
            CreateEvent(
                NetEvent.EType.Disconnect,
                peer,
                errorCode: socketErrorCode,
                disconnectReason: reason,
                readerSource: eventData);
        }

        private void CreateEvent(
            NetEvent.EType type,
            LiteNetPeer peer = null,
            IPEndPoint remoteEndPoint = null,
            SocketError errorCode = 0,
            int latency = 0,
            DisconnectReason disconnectReason = DisconnectReason.ConnectionFailed,
            ConnectionRequest connectionRequest = null,
            DeliveryMethod deliveryMethod = DeliveryMethod.Unreliable,
            byte channelNumber = 0,
            NetPacket readerSource = null,
            object userData = null)
        {
            NetEvent evt;
            bool unsyncEvent = UnsyncedEvents;

            if (type == NetEvent.EType.Connect)
                Interlocked.Increment(ref _connectedPeersCount);
            else if (type == NetEvent.EType.MessageDelivered)
                unsyncEvent = UnsyncedDeliveryEvent;

            lock (_eventLock)
            {
                evt = _netEventPoolHead;
                if (evt == null)
                    evt = new NetEvent(this);
                else
                    _netEventPoolHead = evt.Next;
            }

            evt.Next = null;
            evt.Type = type;
            evt.DataReader.SetSource(readerSource, readerSource?.HeaderSize ?? 0);
            evt.Peer = peer;
            evt.RemoteEndPoint = remoteEndPoint;
            evt.Latency = latency;
            evt.ErrorCode = errorCode;
            evt.DisconnectReason = disconnectReason;
            evt.ConnectionRequest = connectionRequest;
            evt.DeliveryMethod = deliveryMethod;
            evt.ChannelNumber = channelNumber;
            evt.UserData = userData;

            if (unsyncEvent || _manualMode)
            {
                ProcessEvent(evt);
            }
            else
            {
                lock (_eventLock)
                {
                    if (_pendingEventTail == null)
                        _pendingEventHead = evt;
                    else
                        _pendingEventTail.Next = evt;
                    _pendingEventTail = evt;
                }
            }
        }

        protected virtual void ProcessEvent(NetEvent evt)
        {
            NetDebug.Write("[NM] Processing event: " + evt.Type);
            bool emptyData = evt.DataReader.IsNull;
            switch (evt.Type)
            {
                case NetEvent.EType.Connect:
                    _netEventListener.OnPeerConnected(evt.Peer);
                    break;
                case NetEvent.EType.Disconnect:
                    var info = new DisconnectInfo
                    {
                        Reason = evt.DisconnectReason,
                        AdditionalData = evt.DataReader,
                        SocketErrorCode = evt.ErrorCode
                    };
                    _netEventListener.OnPeerDisconnected(evt.Peer, info);
                    break;
                case NetEvent.EType.Receive:
                    _netEventListener.OnNetworkReceive(evt.Peer, evt.DataReader, evt.DeliveryMethod);
                    break;
                case NetEvent.EType.ReceiveUnconnected:
                    _netEventListener.OnNetworkReceiveUnconnected(evt.RemoteEndPoint, evt.DataReader, UnconnectedMessageType.BasicMessage);
                    break;
                case NetEvent.EType.Broadcast:
                    _netEventListener.OnNetworkReceiveUnconnected(evt.RemoteEndPoint, evt.DataReader, UnconnectedMessageType.Broadcast);
                    break;
                case NetEvent.EType.Error:
                    _netEventListener.OnNetworkError(evt.RemoteEndPoint, evt.ErrorCode);
                    break;
                case NetEvent.EType.ConnectionLatencyUpdated:
                    _netEventListener.OnNetworkLatencyUpdate(evt.Peer, evt.Latency);
                    break;
                case NetEvent.EType.ConnectionRequest:
                    _netEventListener.OnConnectionRequest(evt.ConnectionRequest);
                    break;
                case NetEvent.EType.MessageDelivered:
                    _netEventListener.OnMessageDelivered(evt.Peer, evt.UserData);
                    break;
                case NetEvent.EType.PeerAddressChanged:
                    _peersLock.EnterUpgradeableReadLock();
                    IPEndPoint previousAddress = null;
                    if (ContainsPeer(evt.Peer))
                    {
                        _peersLock.EnterWriteLock();
                        RemovePeerFromSet(evt.Peer);
                        previousAddress = new IPEndPoint(evt.Peer.Address, evt.Peer.Port);
                        evt.Peer.FinishEndPointChange(evt.RemoteEndPoint);
                        AddPeerToSet(evt.Peer);
                        _peersLock.ExitWriteLock();
                    }
                    _peersLock.ExitUpgradeableReadLock();
                    if (previousAddress != null)
                        _netEventListener.OnPeerAddressChanged(evt.Peer, previousAddress);
                    break;
            }
            if (emptyData)
                RecycleEvent(evt);
            else if (AutoRecycle)
                evt.DataReader.RecycleInternal();
        }

        internal void RecycleEvent(NetEvent evt)
        {
            evt.Peer = null;
            evt.ErrorCode = 0;
            evt.RemoteEndPoint = null;
            evt.ConnectionRequest = null;
            lock (_eventLock)
            {
                evt.Next = _netEventPoolHead;
                _netEventPoolHead = evt;
            }
        }

        protected virtual void ProcessNtpRequests(float elapsedMilliseconds)
        {
            //not used in lite version
        }

        private void UpdateLogic()
        {
            var peersToRemove = new List<LiteNetPeer>();
            var stopwatch = new Stopwatch();
            stopwatch.Start();

            while (_isRunning)
            {
                try
                {
                    ProcessDelayedPackets();
                    float elapsed = (float)(stopwatch.ElapsedTicks / (double)Stopwatch.Frequency * 1000.0);
                    elapsed = elapsed <= 0.0f ? 0.001f : elapsed;
                    stopwatch.Restart();

                    for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
                    {
                        if (netPeer.ConnectionState == ConnectionState.Disconnected &&
                            netPeer.TimeSinceLastPacket > DisconnectTimeout)
                        {
                            peersToRemove.Add(netPeer);
                        }
                        else
                        {
                            netPeer.Update(elapsed);
                        }
                    }

                    if (peersToRemove.Count > 0)
                    {
                        _peersLock.EnterWriteLock();
                        for (int i = 0; i < peersToRemove.Count; i++)
                            RemovePeer(peersToRemove[i], false);
                        _peersLock.ExitWriteLock();
                        peersToRemove.Clear();
                    }

                    ProcessNtpRequests(elapsed);

                    int sleepTime = UpdateTime - (int)stopwatch.ElapsedMilliseconds;
                    if (sleepTime > 0)
                        _updateTriggerEvent.WaitOne(sleepTime);
                }
                catch (ThreadAbortException)
                {
                    return;
                }
                catch (Exception e)
                {
                    NetDebug.WriteError("[NM] LogicThread error: " + e);
                }
            }
            stopwatch.Stop();
        }

        [Conditional("DEBUG"), Conditional("SIMULATE_NETWORK")]
        private void ProcessDelayedPackets()
        {
            if (!SimulateLatency)
                return;

            var time = DateTime.UtcNow;
            lock (_pingSimulationList)
            {
                for (int i = 0; i < _pingSimulationList.Count; i++)
                {
                    var incomingData = _pingSimulationList[i];
                    if (incomingData.TimeWhenGet <= time)
                    {
                        HandleMessageReceived(incomingData.Data, incomingData.EndPoint);
                        _pingSimulationList.RemoveAt(i);
                        i--;
                    }
                }
            }

#if DEBUG || SIMULATE_NETWORK
            lock (_outboundSimulationList)
            {
                for (int i = 0; i < _outboundSimulationList.Count; i++)
                {
                    var outboundData = _outboundSimulationList[i];
                    if (outboundData.TimeWhenSend <= time)
                    {
                        // Send the delayed packet directly to socket layer bypassing simulation
                        SendRawCore(outboundData.Data, outboundData.Start, outboundData.Length, outboundData.EndPoint);
                        _outboundSimulationList.RemoveAt(i);
                        i--;
                    }
                }
            }
#endif
        }


        // Manual mode only. elapsedMilliseconds is time since the previous update.
        public void ManualUpdate(float elapsedMilliseconds)
        {
            if (!_manualMode)
                return;

            for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
            {
                if (netPeer.ConnectionState == ConnectionState.Disconnected && netPeer.TimeSinceLastPacket > DisconnectTimeout)
                {
                    RemovePeer(netPeer, false);
                }
                else
                {
                    netPeer.Update(elapsedMilliseconds);
                }
            }
            ProcessNtpRequests(elapsedMilliseconds);
        }

        protected virtual LiteNetPeer CreateOutgoingPeer(IPEndPoint remoteEndPoint, int id, byte connectNum, ReadOnlySpan<byte> connectData) =>
            new LiteNetPeer(this, remoteEndPoint, id, connectNum, connectData);

        protected virtual LiteNetPeer CreateIncomingPeer(ConnectionRequest request, int id) =>
            new LiteNetPeer(this, request, id);

        protected virtual LiteNetPeer CreateRejectPeer(IPEndPoint remoteEndPoint, int id) =>
            new LiteNetPeer(this, remoteEndPoint, id);

        internal LiteNetPeer OnConnectionSolved(ConnectionRequest request, byte[] rejectData, int start, int length)
        {
            LiteNetPeer netPeer = null;

            if (request.Result == ConnectionRequestResult.RejectForce)
            {
                NetDebug.Write(NetLogLevel.Trace, "[NM] Peer connect reject force.");
                if (rejectData != null && length > 0)
                {
                    var shutdownPacket = PoolGetWithProperty(PacketProperty.Disconnect, length);
                    shutdownPacket.ConnectionNumber = request.InternalPacket.ConnectionNumber;
                    FastBitConverter.GetBytes(shutdownPacket.RawData, 1, request.InternalPacket.ConnectionTime);
                    if (shutdownPacket.Size >= NetConstants.PossibleMtu[0])
                        NetDebug.WriteError("[Peer] Disconnect additional data size more than MTU!");
                    else
                        Buffer.BlockCopy(rejectData, start, shutdownPacket.RawData, 9, length);
                    SendRawAndRecycle(shutdownPacket, request.RemoteEndPoint);
                }
                lock (_requestsDict)
                    _requestsDict.Remove(request.RemoteEndPoint);
            }
            else lock (_requestsDict)
            {
                if (TryGetPeer(request.RemoteEndPoint, out netPeer))
                {
                }
                else if (request.Result == ConnectionRequestResult.Reject)
                {
                    netPeer = CreateRejectPeer(request.RemoteEndPoint, GetNextPeerId());
                    netPeer.Reject(request.InternalPacket, rejectData, start, length);
                    AddPeer(netPeer);
                    NetDebug.Write(NetLogLevel.Trace, "[NM] Peer connect reject.");
                }
                else 
                {
                    netPeer = CreateIncomingPeer(request, GetNextPeerId());
                    AddPeer(netPeer);
                    CreateEvent(NetEvent.EType.Connect, netPeer);
                    NetDebug.Write(NetLogLevel.Trace, $"[NM] Received peer connection Id: {netPeer.ConnectTime}, EP: {netPeer}");
                }
                _requestsDict.Remove(request.RemoteEndPoint);
            }

            return netPeer;
        }

        private int GetNextPeerId() =>
            _peerIds.TryDequeue(out int id) ? id : _lastPeerId++;

        private void ProcessConnectRequest(
            IPEndPoint remoteEndPoint,
            LiteNetPeer netPeer,
            NetConnectRequestPacket connRequest)
        {
            if (netPeer != null)
            {
                var processResult = netPeer.ProcessConnectRequest(connRequest);
                NetDebug.Write($"ConnectRequest LastId: {netPeer.ConnectTime}, NewId: {connRequest.ConnectionTime}, EP: {remoteEndPoint}, Result: {processResult}");

                switch (processResult)
                {
                    case ConnectRequestResult.Reconnection:
                        DisconnectPeerForce(netPeer, DisconnectReason.Reconnect, 0, null);
                        RemovePeer(netPeer, true);
                        break;
                    case ConnectRequestResult.NewConnection:
                        RemovePeer(netPeer, true);
                        break;
                    case ConnectRequestResult.P2PLose:
                        DisconnectPeerForce(netPeer, DisconnectReason.PeerToPeerConnection, 0, null);
                        RemovePeer(netPeer, true);
                        break;
                    default:
                        return;
                }
                if (processResult != ConnectRequestResult.P2PLose)
                    connRequest.ConnectionNumber = (byte)((netPeer.ConnectionNum + 1) % NetConstants.MaxConnectionNumber);
            }
            else
            {
                NetDebug.Write($"ConnectRequest Id: {connRequest.ConnectionTime}, EP: {remoteEndPoint}");
            }

            ConnectionRequest req;
            lock (_requestsDict)
            {
                if (_requestsDict.TryGetValue(remoteEndPoint, out req))
                {
                    req.UpdateRequest(connRequest);
                    return;
                }
                req = new ConnectionRequest(remoteEndPoint, connRequest, this);
                _requestsDict.Add(remoteEndPoint, req);
            }
            NetDebug.Write($"[NM] Creating request event: {connRequest.ConnectionTime}");
            CreateEvent(NetEvent.EType.ConnectionRequest, connectionRequest: req);
        }

        private void OnMessageReceived(NetPacket packet, IPEndPoint remoteEndPoint)
        {
            if (packet.Size == 0)
            {
                PoolRecycle(packet);
                return;
            }

            _dropPacket = false;
            HandleSimulateLatency(packet, remoteEndPoint);
            HandleSimulatePacketLoss();
            if (_dropPacket)
            {
                return;
            }

            HandleMessageReceived(packet, remoteEndPoint);
        }

        [Conditional("DEBUG"), Conditional("SIMULATE_NETWORK")]
        private void HandleSimulateLatency(NetPacket packet, IPEndPoint remoteEndPoint)
        {
            if (!SimulateLatency)
            {
                return;
            }

            int roundTripLatency = _randomGenerator.Next(SimulationMinLatency, SimulationMaxLatency);
            int inboundLatency = roundTripLatency / 2;
            if (inboundLatency > MinLatencyThreshold)
            {
                lock (_pingSimulationList)
                {
                    _pingSimulationList.Add(new IncomingData
                    {
                        Data = packet,
                        EndPoint = remoteEndPoint,
                        TimeWhenGet = DateTime.UtcNow.AddMilliseconds(inboundLatency)
                    });
                }
                _dropPacket = true;
            }
        }

        [Conditional("DEBUG"), Conditional("SIMULATE_NETWORK")]
        private void HandleSimulatePacketLoss()
        {
            if (SimulatePacketLoss && _randomGenerator.NextDouble() * 100 < SimulationPacketLossChance)
            {
                _dropPacket = true;
            }
        }

#if DEBUG || SIMULATE_NETWORK
        private bool HandleSimulateOutboundLatency(byte[] data, int start, int length, IPEndPoint remoteEndPoint)
        {
            if (!SimulateLatency)
            {
                return false;
            }

            int roundTripLatency = _randomGenerator.Next(SimulationMinLatency, SimulationMaxLatency);
            int outboundLatency = roundTripLatency / 2;
            if (outboundLatency > MinLatencyThreshold)
            {
                // Create a copy of the data to avoid issues with recycled packets
                byte[] dataCopy = new byte[length];
                Array.Copy(data, start, dataCopy, 0, length);

                lock (_outboundSimulationList)
                {
                    _outboundSimulationList.Add(new OutboundDelayedPacket
                    {
                        Data = dataCopy,
                        Start = 0,
                        Length = length,
                        EndPoint = remoteEndPoint,
                        TimeWhenSend = DateTime.UtcNow.AddMilliseconds(outboundLatency)
                    });
                }

                return true;
            }
            return false;
        }
#endif

#if DEBUG || SIMULATE_NETWORK
        private bool HandleSimulateOutboundPacketLoss()
        {
            bool shouldDrop = SimulatePacketLoss && _randomGenerator.NextDouble() * 100 < SimulationPacketLossChance;
            return shouldDrop;
        }
#endif

        internal virtual bool CustomMessageHandle(NetPacket packet, IPEndPoint remoteEndPoint) =>
            false;

        private void HandleMessageReceived(NetPacket packet, IPEndPoint remoteEndPoint)
        {
            var originalPacketSize = packet.Size;
            if (EnableStatistics)
            {
                Statistics.IncrementPacketsReceived();
                Statistics.AddBytesReceived(originalPacketSize);
            }

            if (CustomMessageHandle(packet, remoteEndPoint))
                return;

            if (_extraPacketLayer != null)
            {
                _extraPacketLayer.ProcessInboundPacket(ref remoteEndPoint, ref packet.RawData, ref packet.Size);
                if (packet.Size == 0)
                    return;
            }

            if (!packet.Verify())
            {
                NetDebug.WriteError("[NM] DataReceived: bad!");
                PoolRecycle(packet);
                return;
            }

            switch (packet.Property)
            {
                case PacketProperty.ConnectRequest:
                    if (NetConnectRequestPacket.GetProtocolId(packet) != NetConstants.ProtocolId)
                    {
                        SendRawAndRecycle(PoolGetWithProperty(PacketProperty.InvalidProtocol), remoteEndPoint);
                        return;
                    }
                    break;
                case PacketProperty.Broadcast:
                    if (!BroadcastReceiveEnabled)
                        return;
                    CreateEvent(NetEvent.EType.Broadcast, remoteEndPoint: remoteEndPoint, readerSource: packet);
                    return;
                case PacketProperty.UnconnectedMessage:
                    if (!UnconnectedMessagesEnabled)
                        return;
                    CreateEvent(NetEvent.EType.ReceiveUnconnected, remoteEndPoint: remoteEndPoint, readerSource: packet);
                    return;
                case PacketProperty.NatMessage:
                    if (NatPunchEnabled)
                        NatPunchModule.ProcessMessage(remoteEndPoint, packet);
                    return;
            }

            bool peerFound = remoteEndPoint is LiteNetPeer netPeer || TryGetPeer(remoteEndPoint, out netPeer);

            if (peerFound && EnableStatistics)
            {
                netPeer.Statistics.IncrementPacketsReceived();
                netPeer.Statistics.AddBytesReceived(originalPacketSize);
            }

            switch (packet.Property)
            {
                case PacketProperty.ConnectRequest:
                    var connRequest = NetConnectRequestPacket.FromData(packet);
                    if (connRequest != null)
                        ProcessConnectRequest(remoteEndPoint, netPeer, connRequest);
                    break;
                case PacketProperty.PeerNotFound:
                    if (peerFound) //local
                    {
                        if (netPeer.ConnectionState != ConnectionState.Connected)
                            return;
                        if (packet.Size == 1)
                        {
                            //first reply
                            //send NetworkChanged packet
                            netPeer.ResetMtu();
                            SendRaw(NetConnectAcceptPacket.MakeNetworkChanged(netPeer), remoteEndPoint);
                            NetDebug.Write($"PeerNotFound sending connection info: {remoteEndPoint}");
                        }
                        else if (packet.Size == 2 && packet.RawData[1] == 1)
                        {
                            //second reply
                            DisconnectPeerForce(netPeer, DisconnectReason.PeerNotFound, 0, null);
                        }
                    }
                    else if (packet.Size > 1) //remote
                    {
                        bool isOldPeer = false;

                        if (AllowPeerAddressChange)
                        {
                            NetDebug.Write($"[NM] Looks like address change: {packet.Size}");
                            var remoteData = NetConnectAcceptPacket.FromData(packet);
                            if (remoteData != null &&
                                remoteData.PeerNetworkChanged &&
                                remoteData.PeerId < _peersArray.Length)
                            {
                                _peersLock.EnterUpgradeableReadLock();
                                var peer = _peersArray[remoteData.PeerId];
                                _peersLock.ExitUpgradeableReadLock();
                                if (peer != null &&
                                    peer.ConnectTime == remoteData.ConnectionTime &&
                                    peer.ConnectionNum == remoteData.ConnectionNumber)
                                {
                                    if (peer.ConnectionState == ConnectionState.Connected)
                                    {
                                        peer.InitiateEndPointChange();
                                        CreateEvent(NetEvent.EType.PeerAddressChanged, peer, remoteEndPoint);
                                        NetDebug.Write("[NM] PeerNotFound change address of remote peer");
                                    }
                                    isOldPeer = true;
                                }
                            }
                        }

                        PoolRecycle(packet);

                        if (!isOldPeer)
                        {
                            var secondResponse = PoolGetWithProperty(PacketProperty.PeerNotFound, 1);
                            secondResponse.RawData[1] = 1;
                            SendRawAndRecycle(secondResponse, remoteEndPoint);
                        }
                    }
                    break;
                case PacketProperty.InvalidProtocol:
                    if (peerFound && netPeer.ConnectionState == ConnectionState.Outgoing)
                        DisconnectPeerForce(netPeer, DisconnectReason.InvalidProtocol, 0, null);
                    break;
                case PacketProperty.Disconnect:
                    if (peerFound)
                    {
                        var disconnectResult = netPeer.ProcessDisconnect(packet);
                        if (disconnectResult == DisconnectResult.None)
                        {
                            PoolRecycle(packet);
                            return;
                        }
                        DisconnectPeerForce(
                            netPeer,
                            disconnectResult == DisconnectResult.Disconnect
                            ? DisconnectReason.RemoteConnectionClose
                            : DisconnectReason.ConnectionRejected,
                            0, packet);
                    }
                    else
                    {
                        PoolRecycle(packet);
                    }
                    SendRawAndRecycle(PoolGetWithProperty(PacketProperty.ShutdownOk), remoteEndPoint);
                    break;
                case PacketProperty.ConnectAccept:
                    if (!peerFound)
                        return;
                    var connAccept = NetConnectAcceptPacket.FromData(packet);
                    if (connAccept != null && netPeer.ProcessConnectAccept(connAccept))
                        CreateEvent(NetEvent.EType.Connect, netPeer);
                    break;
                default:
                    if (peerFound)
                        netPeer.ProcessPacket(packet);
                    else
                        SendRawAndRecycle(PoolGetWithProperty(PacketProperty.PeerNotFound), remoteEndPoint);
                    break;
            }
        }

        internal void CreateReceiveEvent(NetPacket packet, DeliveryMethod method, byte channelNumber, int headerSize, LiteNetPeer fromPeer)
        {
            NetEvent evt;

            if (UnsyncedEvents || UnsyncedReceiveEvent || _manualMode)
            {
                lock (_eventLock)
                {
                    evt = _netEventPoolHead;
                    if (evt == null)
                        evt = new NetEvent(this);
                    else
                        _netEventPoolHead = evt.Next;
                }
                evt.Next = null;
                evt.Type = NetEvent.EType.Receive;
                evt.DataReader.SetSource(packet, headerSize);
                evt.Peer = fromPeer;
                evt.DeliveryMethod = method;
                evt.ChannelNumber = channelNumber;
                ProcessEvent(evt);
            }
            else
            {
                lock (_eventLock)
                {
                    evt = _netEventPoolHead;
                    if (evt == null)
                        evt = new NetEvent(this);
                    else
                        _netEventPoolHead = evt.Next;

                    evt.Next = null;
                    evt.Type = NetEvent.EType.Receive;
                    evt.DataReader.SetSource(packet, headerSize);
                    evt.Peer = fromPeer;
                    evt.DeliveryMethod = method;
                    evt.ChannelNumber = channelNumber;

                    if (_pendingEventTail == null)
                        _pendingEventHead = evt;
                    else
                        _pendingEventTail.Next = evt;
                    _pendingEventTail = evt;
                }
            }
        }

        // Uses channel 0.
        public void SendToAll(NetDataWriter writer, DeliveryMethod options) =>
            SendToAll(writer.Data, 0, writer.Length, options);

        // Uses channel 0.
        public void SendToAll(byte[] data, DeliveryMethod options) =>
            SendToAll(data, 0, data.Length, options);

        // Uses channel 0.
        public void SendToAll(byte[] data, int start, int length, DeliveryMethod options)
        {
            try
            {
                _peersLock.EnterReadLock();
                for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
                    netPeer.Send(data, start, length, options);
            }
            finally
            {
                _peersLock.ExitReadLock();
            }
        }

        // Uses channel 0.
        public void SendToAll(NetDataWriter writer, DeliveryMethod options, LiteNetPeer excludePeer) =>
            SendToAll(writer.Data, 0, writer.Length, options, excludePeer);

        // Uses channel 0.
        public void SendToAll(byte[] data, DeliveryMethod options, LiteNetPeer excludePeer) =>
            SendToAll(data, 0, data.Length, options, excludePeer);

        public void SendToAll(byte[] data, int start, int length, DeliveryMethod options, LiteNetPeer excludePeer)
        {
            try
            {
                _peersLock.EnterReadLock();
                for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
                {
                    if (netPeer != excludePeer)
                        netPeer.Send(data, start, length, options);
                }
            }
            finally
            {
                _peersLock.ExitReadLock();
            }
        }

        // Uses channel 0.
        public void SendToAll(ReadOnlySpan<byte> data, DeliveryMethod options) =>
            SendToAll(data, options, null);

        // Uses channel 0.
        public void SendToAll(ReadOnlySpan<byte> data, DeliveryMethod options, LiteNetPeer excludePeer)
        {
            try
            {
                _peersLock.EnterReadLock();
                for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
                {
                    if (netPeer != excludePeer)
                        netPeer.Send(data, options);
                }
            }
            finally
            {
                _peersLock.ExitReadLock();
            }
        }

        public bool SendUnconnectedMessage(ReadOnlySpan<byte> message, IPEndPoint remoteEndPoint)
        {
            int headerSize = NetPacket.GetHeaderSize(PacketProperty.UnconnectedMessage);
            var packet = PoolGetPacket(message.Length + headerSize);
            packet.Property = PacketProperty.UnconnectedMessage;
            message.CopyTo(new Span<byte>(packet.RawData, headerSize, message.Length));
            return SendRawAndRecycle(packet, remoteEndPoint) > 0;
        }

        // Binds an available port and starts the logic thread.
        public bool Start() =>
            Start(0);

        // Starts the logic thread as well as the listening socket.
        public bool Start(IPAddress addressIPv4, IPAddress addressIPv6, int port) =>
            Start(addressIPv4, addressIPv6, port, false);

        // Starts the logic thread as well as the listening socket.
        public bool Start(string addressIPv4, string addressIPv6, int port)
        {
            IPAddress ipv4 = NetUtils.ResolveAddress(addressIPv4);
            IPAddress ipv6 = NetUtils.ResolveAddress(addressIPv6);
            return Start(ipv4, ipv6, port);
        }

        // Starts the logic thread as well as the listening socket.
        public bool Start(int port) =>
            Start(IPAddress.Any, IPAddress.IPv6Any, port);

        // In manual mode, call PollEvents to receive packets and ManualUpdate to update and send.
        public bool StartInManualMode(IPAddress addressIPv4, IPAddress addressIPv6, int port) =>
            Start(addressIPv4, addressIPv6, port, true);

        // In manual mode, call PollEvents to receive packets and ManualUpdate to update and send.
        public bool StartInManualMode(string addressIPv4, string addressIPv6, int port)
        {
            IPAddress ipv4 = NetUtils.ResolveAddress(addressIPv4);
            IPAddress ipv6 = NetUtils.ResolveAddress(addressIPv6);
            return StartInManualMode(ipv4, ipv6, port);
        }

        // In manual mode, call PollEvents to receive packets and ManualUpdate to update and send.
        public bool StartInManualMode(int port) =>
            StartInManualMode(IPAddress.Any, IPAddress.IPv6Any, port);

        public bool SendUnconnectedMessage(byte[] message, IPEndPoint remoteEndPoint) =>
            SendUnconnectedMessage(message, 0, message.Length, remoteEndPoint);

        // Resolves DNS synchronously and allocates an endpoint; cache the endpoint for repeated sends.
        public bool SendUnconnectedMessage(NetDataWriter writer, string address, int port) =>
            SendUnconnectedMessage(writer.Data, 0, writer.Length, NetUtils.MakeEndPoint(address, port));

        public bool SendUnconnectedMessage(NetDataWriter writer, IPEndPoint remoteEndPoint) =>
            SendUnconnectedMessage(writer.Data, 0, writer.Length, remoteEndPoint);

        public bool SendUnconnectedMessage(byte[] message, int start, int length, IPEndPoint remoteEndPoint)
        {
            //No need for CRC here, SendRaw does that
            NetPacket packet = PoolGetWithData(PacketProperty.UnconnectedMessage, message, start, length);
            return SendRawAndRecycle(packet, remoteEndPoint) > 0;
        }

        // Wakes the update thread asynchronously.
        public void TriggerUpdate() =>
            _updateTriggerEvent.Set();

        // Call from the game update. Manual mode also receives from the socket here, which can be slow.
        public void PollEvents()
        {
            if (_manualMode)
            {
                if (_udpSocketv4 != null)
                    ManualReceive(_udpSocketv4, _bufferEndPointv4);
                if (_udpSocketv6 != null && _udpSocketv6 != _udpSocketv4)
                    ManualReceive(_udpSocketv6, _bufferEndPointv6);
                ProcessDelayedPackets();
                return;
            }
            if (UnsyncedEvents)
                return;
            NetEvent pendingEvent;
            lock (_eventLock)
            {
                pendingEvent = _pendingEventHead;
                _pendingEventHead = null;
                _pendingEventTail = null;
            }

            while (pendingEvent != null)
            {
                var next = pendingEvent.Next;
                ProcessEvent(pendingEvent);
                pendingEvent = next;
            }
        }

        // Throws InvalidOperationException unless the manager is running (call Start first).
        // Returns a new peer, an existing connected peer, or null for a pending connection request.
        public LiteNetPeer Connect(string address, int port, string key) =>
            Connect(address, port, NetDataWriter.FromString(key));

        // Throws InvalidOperationException unless the manager is running (call Start first).
        // Returns a new peer, an existing connected peer, or null for a pending connection request.
        public LiteNetPeer Connect(string address, int port, NetDataWriter connectionData)
        {
            IPEndPoint ep;
            try
            {
                ep = NetUtils.MakeEndPoint(address, port);
            }
            catch
            {
                CreateEvent(NetEvent.EType.Disconnect, disconnectReason: DisconnectReason.UnknownHost);
                return null;
            }
            return Connect(ep, connectionData);
        }

        // Throws InvalidOperationException unless the manager is running (call Start first).
        // Returns a new peer, an existing connected peer, or null for a pending connection request.
        public LiteNetPeer Connect(IPEndPoint target, string key) =>
            Connect(target, NetDataWriter.FromString(key));

        // Throws InvalidOperationException unless the manager is running (call Start first).
        // Returns a new peer, an existing connected peer, or null for a pending connection request.
        public LiteNetPeer Connect(IPEndPoint target, NetDataWriter connectionData)
        {
            if (!_isRunning)
                throw new InvalidOperationException("Client is not running");

            lock (_requestsDict)
            {
                if (_requestsDict.ContainsKey(target))
                    return null;

                byte connectionNumber = 0;
                if (TryGetPeer(target, out var peer))
                {
                    switch (peer.ConnectionState)
                    {
                        case ConnectionState.Connected:
                        case ConnectionState.Outgoing:
                            return peer;
                    }
                    connectionNumber = (byte)((peer.ConnectionNum + 1) % NetConstants.MaxConnectionNumber);
                    RemovePeer(peer, true);
                }

                peer = CreateOutgoingPeer(target, GetNextPeerId(), connectionNumber, connectionData.AsReadOnlySpan());
                AddPeer(peer);
                return peer;
            }
        }

        // Throws InvalidOperationException unless the manager is running (call Start first).
        // Returns a new peer, an existing connected peer, or null for a pending connection request.
        public LiteNetPeer Connect(IPEndPoint target, ReadOnlySpan<byte> connectionData)
        {
            if (!_isRunning)
                throw new InvalidOperationException("Client is not running");

            lock (_requestsDict)
            {
                if (_requestsDict.ContainsKey(target))
                    return null;

                byte connectionNumber = 0;
                if (TryGetPeer(target, out var peer))
                {
                    switch (peer.ConnectionState)
                    {
                        case ConnectionState.Connected:
                        case ConnectionState.Outgoing:
                            return peer;
                    }
                    connectionNumber = (byte)((peer.ConnectionNum + 1) % NetConstants.MaxConnectionNumber);
                    RemovePeer(peer, true);
                }

                peer = CreateOutgoingPeer(target, GetNextPeerId(), connectionNumber, connectionData);
                AddPeer(peer);
                return peer;
            }
        }

        // Closes connections and stops all network threads.
        public void Stop() =>
            Stop(true);

        // Closes connections and stops all network threads.
        public void Stop(bool sendDisconnectMessages)
        {
            if (!_isRunning)
                return;
            NetDebug.Write("[NM] Stop");

            for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
                netPeer.Shutdown(null, 0, 0, !sendDisconnectMessages);

            CloseSocket();

#if UNITY_SOCKET_FIX
            if (_useSocketFix)
            {
                _pausedSocketFix.Deinitialize();
                _pausedSocketFix = null;
            }
#endif

            _updateTriggerEvent.Set();
            if (!_manualMode)
            {
                _logicThread.Join();
                _logicThread = null;
            }

            ClearPeerSet();
            _peerIds = new ConcurrentQueue<int>();
            _lastPeerId = 0;

            ClearPingSimulationList();
            ClearOutboundSimulationList();

            _connectedPeersCount = 0;
            _pendingEventHead = null;
            _pendingEventTail = null;
        }

        [Conditional("DEBUG"), Conditional("SIMULATE_NETWORK")]
        private void ClearPingSimulationList()
        {
            lock (_pingSimulationList)
                _pingSimulationList.Clear();
        }

        [Conditional("DEBUG"), Conditional("SIMULATE_NETWORK")]
        private void ClearOutboundSimulationList()
        {
#if DEBUG || SIMULATE_NETWORK
            lock (_outboundSimulationList)
                _outboundSimulationList.Clear();
#endif
        }

        // peerState accepts combined flags.
        public int GetPeersCount(ConnectionState peerState)
        {
            int count = 0;
            _peersLock.EnterReadLock();
            for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
            {
                if ((netPeer.ConnectionState & peerState) != 0)
                    count++;
            }
            _peersLock.ExitReadLock();
            return count;
        }

        public void GetPeers(List<LiteNetPeer> peers, ConnectionState peerState)
        {
            peers.Clear();
            _peersLock.EnterReadLock();
            for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
            {
                if ((netPeer.ConnectionState & peerState) != 0)
                    peers.Add(netPeer);
            }
            _peersLock.ExitReadLock();
        }

        public void GetConnectedPeers(List<LiteNetPeer> peers) =>
            GetPeers(peers, ConnectionState.Connected);

        public void DisconnectAll() =>
            DisconnectAll(null, 0, 0);

        // The disconnect packet, including its 9-byte header, must be smaller than MTU or additional data is not copied.
        public void DisconnectAll(byte[] data, int start, int count)
        {
            _peersLock.EnterReadLock();
            for (var netPeer = _headPeer; netPeer != null; netPeer = netPeer.NextPeer)
            {
                DisconnectPeer(
                    netPeer,
                    DisconnectReason.DisconnectPeerCalled,
                    0,
                    false,
                    data,
                    start,
                    count,
                    null);
            }
            _peersLock.ExitReadLock();
        }

        public void DisconnectPeerForce(LiteNetPeer peer) =>
            DisconnectPeerForce(peer, DisconnectReason.DisconnectPeerCalled, 0, null);

        public void DisconnectPeer(LiteNetPeer peer) =>
            DisconnectPeer(peer, null, 0, 0);

        // The disconnect packet, including its 9-byte header, must be smaller than MTU or additional data is not copied.
        public void DisconnectPeer(LiteNetPeer peer, byte[] data) =>
            DisconnectPeer(peer, data, 0, data.Length);

        // The disconnect packet, including its 9-byte header, must be smaller than MTU or additional data is not copied.
        public void DisconnectPeer(LiteNetPeer peer, NetDataWriter writer) =>
            DisconnectPeer(peer, writer.Data, 0, writer.Length);

        // The disconnect packet, including its 9-byte header, must be smaller than MTU or additional data is not copied.
        public void DisconnectPeer(LiteNetPeer peer, byte[] data, int start, int count)
        {
            DisconnectPeer(
                peer,
                DisconnectReason.DisconnectPeerCalled,
                0,
                false,
                data,
                start,
                count,
                null);
        }

        public NetPeerEnumerator<LiteNetPeer> GetEnumerator() =>
            new NetPeerEnumerator<LiteNetPeer>(_headPeer);

        IEnumerator<LiteNetPeer> IEnumerable<LiteNetPeer>.GetEnumerator() =>
            new NetPeerEnumerator<LiteNetPeer>(_headPeer);

        IEnumerator IEnumerable.GetEnumerator() =>
            new NetPeerEnumerator<LiteNetPeer>(_headPeer);
    }
}
