using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace RimCord.Core.Ipc
{
    public enum IpcConnectionState { Stopped, Disconnected, Connecting, Connected }

    public sealed class IpcStatus
    {
        public IpcConnectionState State;
        public string Transport;
        public string Endpoint;
        public double LastAttemptAt = double.NaN;
        public double LastConnectedAt = double.NaN;
        public double LastSendAt = double.NaN;
        public double LastAckAt = double.NaN;
        public double NextSendAt = double.NaN;
        public double NextReconnectAt = double.NaN;
        public int ReconnectAttempts;
        public string LastError;
        public string LastPayload;
        public bool HasPendingSubmission;
    }

    public sealed class DiscordIpcClient : IDisposable
    {
        public const int HandshakeTimeoutMs = 5000;
        private const int ConnectTimeoutMs = 300;

        private readonly string clientId;
        private readonly IIpcTransport transport;
        private readonly IClock clock;
        private readonly Action<string, bool> log;
        private readonly int pid;
        private readonly Backoff backoff;
        private readonly SendRateLimiter limiter;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly object submitLock = new object();
        private readonly ConcurrentQueue<long> acks = new ConcurrentQueue<long>();
        private readonly Dictionary<string, long> nonceToSubmission = new Dictionary<string, long>();

        private Thread worker;
        private volatile bool stopping;
        private volatile bool reconnectRequested;
        private volatile IpcStatus status = new IpcStatus { State = IpcConnectionState.Stopped };

        // guarded by submitLock: the activity the game wants shown (null = cleared)
        private bool hasDesired;
        private PresenceSnapshot desired;
        private long desiredId;

        // worker thread only
        private Connection connection;
        private PresenceSnapshot lastSent;
        private long lastSentId;
        private bool lastSentValid;
        private bool lastSentAcked;
        private long nonceCounter;
        private string lastError;
        private string lastEndpoint;
        private double lastAttemptAt = double.NaN, lastConnectedAt = double.NaN, lastSendAt = double.NaN, lastAckAt = double.NaN;
        private string lastPayload;

        public DiscordIpcClient(string clientId, IIpcTransport transport, IClock clock, Action<string, bool> log, int pid,
            SendRateLimiter limiter = null, Backoff backoff = null)
        {
            this.clientId = clientId;
            this.transport = transport;
            this.clock = clock;
            this.log = log ?? ((m, w) => { });
            this.pid = pid;
            this.limiter = limiter ?? new SendRateLimiter();
            this.backoff = backoff ?? new Backoff(2, 300);
        }

        public IpcStatus Status => status;

        public void Start()
        {
            if (worker != null) return;
            stopping = false;
            worker = new Thread(Run) { IsBackground = true, Name = "RimCord IPC" };
            worker.Start();
        }

        public void Submit(PresenceSnapshot snapshot, long submissionId)
        {
            lock (submitLock)
            {
                hasDesired = true;
                desired = snapshot;
                desiredId = submissionId;
            }
            wake.Set();
        }

        public void RequestReconnect()
        {
            reconnectRequested = true;
            wake.Set();
        }

        public bool TryDequeueAck(out long submissionId) => acks.TryDequeue(out submissionId);

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            var t = worker;
            if (t != null && t != Thread.CurrentThread) t.Join(2000);
            worker = null; // the worker closes its own connection on exit
            status = new IpcStatus { State = IpcConnectionState.Stopped, Transport = transport.Name, LastError = lastError };
        }

        private void Run()
        {
            PublishStatus(IpcConnectionState.Disconnected);
            while (!stopping)
            {
                double wait = 1.0;
                try
                {
                    if (reconnectRequested)
                    {
                        reconnectRequested = false;
                        CloseConnection("reconnect requested");
                        backoff.AllowNow(clock.Now);
                    }

                    if (connection != null && connection.Dead) CloseConnection(connection.DeathReason ?? "connection lost");

                    if (connection == null)
                    {
                        if (backoff.CanAttempt(clock.Now)) TryConnect();
                        wait = connection == null ? Math.Max(0.05, backoff.NextAttemptAt - clock.Now) : 0;
                    }

                    if (connection != null)
                    {
                        ProcessIncoming();
                        wait = TrySend();
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.GetType().Name + ": " + ex.Message;
                    log("IPC worker error: " + lastError, true);
                    CloseConnection(lastError);
                    backoff.RecordFailure(clock.Now);
                }

                PublishStatus(connection != null ? IpcConnectionState.Connected : IpcConnectionState.Disconnected);
                if (stopping) break;
                wake.WaitOne(TimeSpan.FromSeconds(Math.Min(Math.Max(wait, 0.02), 5)));
            }
            CloseConnection("stopped");
        }

        private void TryConnect()
        {
            lastAttemptAt = clock.Now;
            PublishStatus(IpcConnectionState.Connecting);
            string firstError = null;
            foreach (string endpoint in transport.Candidates())
            {
                if (stopping) return;
                Stream stream = transport.TryConnect(endpoint, ConnectTimeoutMs, out string error);
                if (stream == null)
                {
                    if (error != null && error != "not found" && firstError == null) firstError = endpoint + ": " + error;
                    continue;
                }

                var conn = new Connection(stream);
                conn.StartReader();
                try
                {
                    IpcFraming.Write(stream, IpcOpcode.Handshake, IpcPayloads.Handshake(clientId));
                    if (WaitForReady(conn))
                    {
                        connection = conn;
                        lastEndpoint = endpoint;
                        lastConnectedAt = clock.Now;
                        lastError = null;
                        backoff.RecordSuccess();
                        lastSentValid = false; // Discord forgets the activity of a closed connection: resend
                        nonceToSubmission.Clear();
                        log("Connected to Discord via " + endpoint, false);
                        return;
                    }
                    firstError = firstError ?? endpoint + ": handshake failed (" + (conn.DeathReason ?? "no READY") + ")";
                }
                catch (Exception ex)
                {
                    firstError = firstError ?? endpoint + ": " + ex.Message;
                }
                conn.Close();
            }

            lastError = firstError ?? "Discord is not running";
            backoff.RecordFailure(clock.Now);
        }

        private bool WaitForReady(Connection conn)
        {
            double deadline = clock.Now + HandshakeTimeoutMs / 1000.0;
            while (!stopping && clock.Now < deadline)
            {
                if (conn.Frames.TryDequeue(out var frame))
                {
                    if (frame.Opcode == IpcOpcode.Close) { conn.DeathReason = "closed: " + frame.Json; return false; }
                    if (frame.Opcode != IpcOpcode.Frame) continue;
                    var r = IpcPayloads.Parse(frame.Json);
                    if (r != null && r.IsReady) return true;
                    if (r != null && r.IsError) { conn.DeathReason = r.ErrorMessage; return false; }
                    continue;
                }
                if (conn.Dead) return false;
                conn.Signal.WaitOne(50);
            }
            return false;
        }

        private void ProcessIncoming()
        {
            while (connection != null && connection.Frames.TryDequeue(out var frame))
            {
                switch (frame.Opcode)
                {
                    case IpcOpcode.Ping:
                        IpcFraming.Write(connection.Stream, IpcOpcode.Pong, frame.Json);
                        break;
                    case IpcOpcode.Close:
                        CloseConnection("Discord closed the connection: " + frame.Json);
                        backoff.RecordFailure(clock.Now);
                        return;
                    case IpcOpcode.Frame:
                        var r = IpcPayloads.Parse(frame.Json);
                        if (r?.Nonce == null) break;
                        if (nonceToSubmission.TryGetValue(r.Nonce, out long id))
                        {
                            nonceToSubmission.Remove(r.Nonce);
                            if (r.IsError)
                            {
                                lastError = "Discord rejected activity: " + r.ErrorMessage;
                                log(lastError, true);
                            }
                            else
                            {
                                lastAckAt = clock.Now;
                                if (id == lastSentId) lastSentAcked = true;
                                acks.Enqueue(id);
                            }
                        }
                        break;
                }
            }
        }

        private double TrySend()
        {
            PresenceSnapshot snapshot;
            long id;
            lock (submitLock)
            {
                if (!hasDesired) return 1.0;
                snapshot = desired;
                id = desiredId;
            }

            if (lastSentValid && lastSentId == id) return 1.0;

            if (lastSentValid && Equals(lastSent, snapshot))
            {
                // Same content is already on Discord: adopt the new id instead of sending again.
                if (lastSentAcked) acks.Enqueue(id);
                else RekeyNonces(lastSentId, id);
                lastSentId = id;
                return 1.0;
            }

            double now = clock.Now;
            if (!limiter.CanSend(now)) return limiter.NextAllowedAt(now) - now;

            string nonce = "rc" + (++nonceCounter);
            string json = IpcPayloads.SetActivity(pid, snapshot, nonce);
            IpcFraming.Write(connection.Stream, IpcOpcode.Frame, json);
            limiter.TryAcquire(now);
            lastSendAt = now;
            lastPayload = json;
            lastSent = snapshot;
            lastSentId = id;
            lastSentValid = true;
            lastSentAcked = false;
            if (nonceToSubmission.Count > 32) nonceToSubmission.Clear();
            nonceToSubmission[nonce] = id;
            return 1.0;
        }

        private void RekeyNonces(long from, long to)
        {
            var keys = new List<string>();
            foreach (var kv in nonceToSubmission) if (kv.Value == from) keys.Add(kv.Key);
            foreach (var k in keys) nonceToSubmission[k] = to;
        }

        private void CloseConnection(string reason)
        {
            var c = connection;
            connection = null;
            if (c == null) return;
            c.Close();
            lastSentValid = false;
            if (!stopping) log("Disconnected from Discord: " + reason, false);
        }

        private void PublishStatus(IpcConnectionState state)
        {
            bool pending;
            lock (submitLock) pending = hasDesired && !(lastSentValid && lastSentId == desiredId);
            double now = clock.Now;
            status = new IpcStatus
            {
                State = state,
                Transport = transport.Name,
                Endpoint = lastEndpoint,
                LastAttemptAt = lastAttemptAt,
                LastConnectedAt = lastConnectedAt,
                LastSendAt = lastSendAt,
                LastAckAt = lastAckAt,
                NextSendAt = limiter.NextAllowedAt(now),
                NextReconnectAt = state == IpcConnectionState.Connected ? double.NaN : backoff.NextAttemptAt,
                ReconnectAttempts = backoff.Attempts,
                LastError = lastError,
                LastPayload = lastPayload,
                HasPendingSubmission = pending,
            };
        }

        private struct Frame
        {
            public IpcOpcode Opcode;
            public string Json;
        }

        private sealed class Connection
        {
            public readonly Stream Stream;
            public readonly ConcurrentQueue<Frame> Frames = new ConcurrentQueue<Frame>();
            public readonly AutoResetEvent Signal = new AutoResetEvent(false);
            private Thread reader;
            private volatile bool dead;
            public volatile string DeathReason;

            public Connection(Stream stream) { Stream = stream; }

            public bool Dead => dead;

            public void StartReader()
            {
                reader = new Thread(ReadLoop) { IsBackground = true, Name = "RimCord IPC reader" };
                reader.Start();
            }

            private void ReadLoop()
            {
                try
                {
                    while (!dead)
                    {
                        if (!IpcFraming.TryRead(Stream, out var op, out var json))
                        {
                            DeathReason = DeathReason ?? "end of stream";
                            break;
                        }
                        if (Frames.Count < 64) Frames.Enqueue(new Frame { Opcode = op, Json = json });
                        Signal.Set();
                    }
                }
                catch (Exception ex)
                {
                    DeathReason = DeathReason ?? ex.GetType().Name + ": " + ex.Message;
                }
                dead = true;
                Signal.Set();
            }

            public void Close()
            {
                dead = true;
                try { Stream.Dispose(); } catch { }
                Signal.Set();
                reader?.Join(1000);
            }
        }
    }
}
