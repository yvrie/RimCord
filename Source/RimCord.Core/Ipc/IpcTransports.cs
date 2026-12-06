using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace RimCord.Core.Ipc
{
    public interface IIpcTransport
    {
        string Name { get; }
        IEnumerable<string> Candidates();
        Stream TryConnect(string endpoint, int timeoutMs, out string error);
    }

    public static class IpcTransportFactory
    {
        public static bool IsWindows =>
#if NET
            OperatingSystem.IsWindows();
#else
            Environment.OSVersion.Platform == PlatformID.Win32NT || Environment.OSVersion.Platform == PlatformID.Win32Windows;
#endif

        public static IIpcTransport ForCurrentPlatform(bool allowUnofficialClients)
            => IsWindows ? (IIpcTransport)new NamedPipeTransport(allowUnofficialClients) : new UnixSocketTransport();
    }

    public sealed class NamedPipeTransport : IIpcTransport
    {
        private static readonly HashSet<string> TrustedProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Discord", "DiscordCanary", "DiscordPTB", "DiscordDevelopment"
        };

        private readonly bool allowUnofficialClients;

        public NamedPipeTransport(bool allowUnofficialClients) { this.allowUnofficialClients = allowUnofficialClients; }

        public string Name => "Windows named pipe";

        public IEnumerable<string> Candidates() => IpcEndpoints.WindowsPipeNames();

        public Stream TryConnect(string endpoint, int timeoutMs, out string error)
        {
            error = null;
            NamedPipeClientStream pipe = null;
            try
            {
                // Overlapped handle: the reader thread keeps a read pending, which would block every write on a synchronous handle.
                pipe = new NamedPipeClientStream(".", endpoint, PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(timeoutMs);
                if (!allowUnofficialClients && !IsTrustedServer(pipe, out error))
                {
                    pipe.Dispose();
                    return null;
                }
                return pipe;
            }
            catch (TimeoutException) { error = "not found"; }
            catch (IOException ex) { error = ex.Message; }
            catch (UnauthorizedAccessException ex) { error = ex.Message; }
            pipe?.Dispose();
            return null;
        }

        private static bool IsTrustedServer(NamedPipeClientStream pipe, out string error)
        {
            error = null;
            try
            {
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid))
                {
                    error = "could not identify pipe server";
                    return false;
                }
                using (var process = Process.GetProcessById((int)pid))
                {
                    if (TrustedProcessNames.Contains(process.ProcessName)) return true;
                    error = "pipe server is not an official Discord client";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = "pipe server check failed: " + ex.Message;
                return false;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeServerProcessId(SafeHandle pipeHandle, out uint serverProcessId);
    }

    public sealed class UnixSocketTransport : IIpcTransport
    {
        public string Name => "Unix domain socket";

        public IEnumerable<string> Candidates() => IpcEndpoints.UnixSocketPaths(Environment.GetEnvironmentVariable);

        public Stream TryConnect(string endpoint, int timeoutMs, out string error)
        {
            error = null;
            // Sockets are not regular files; a missing path means no Discord instance on this index.
            if (!PathExists(endpoint)) { error = "not found"; return null; }
            Socket socket = null;
            try
            {
                socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(CreateEndPoint(endpoint));
                return new NetworkStream(socket, true);
            }
            catch (SocketException ex) { error = ex.Message; }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            socket?.Dispose();
            return null;
        }

        private static bool PathExists(string path)
        {
            try
            {
                // File.Exists is false for sockets on some runtimes; the directory listing is reliable.
                string dir = Path.GetDirectoryName(path);
                return dir != null && Directory.Exists(dir) && Array.IndexOf(Directory.GetFileSystemEntries(dir, Path.GetFileName(path)), path) >= 0
                    || File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        private static EndPoint CreateEndPoint(string path)
        {
#if NET
            return new UnixDomainSocketEndPoint(path);
#else
            return new UnixEndPoint(path);
#endif
        }
    }

#if !NET
    /// <summary>sockaddr_un endpoint for runtimes without UnixDomainSocketEndPoint (Mono / .NET Framework profile).</summary>
    internal sealed class UnixEndPoint : EndPoint
    {
        private readonly string path;

        public UnixEndPoint(string path) { this.path = path; }

        public override AddressFamily AddressFamily => AddressFamily.Unix;

        public override SocketAddress Serialize()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(path);
            var sa = new SocketAddress(AddressFamily.Unix, 2 + bytes.Length + 1);
            for (int i = 0; i < bytes.Length; i++) sa[2 + i] = bytes[i];
            sa[2 + bytes.Length] = 0;
            return sa;
        }

        public override EndPoint Create(SocketAddress socketAddress)
        {
            int length = socketAddress.Size - 2;
            var bytes = new byte[length];
            for (int i = 0; i < length; i++) bytes[i] = socketAddress[2 + i];
            int end = Array.IndexOf(bytes, (byte)0);
            return new UnixEndPoint(Encoding.UTF8.GetString(bytes, 0, end < 0 ? length : end));
        }

        public override string ToString() => path;
    }
#endif
}
