using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace UnityFab.Bridge
{
    internal sealed class FabReceiver : IDisposable
    {
        private const int MaxPayloadBytes = 8 * 1024 * 1024;
        private const int MaxQueuedAssets = 128;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly TcpListener listener;
        private readonly Thread thread;
        private readonly object clientLock = new object();
        private readonly string unityVersion;
        private readonly string renderer;
        private TcpClient activeClient;
        private volatile bool stopping;

        public readonly ConcurrentQueue<FabAsset> Assets = new ConcurrentQueue<FabAsset>();
        public readonly ConcurrentQueue<string> Errors = new ConcurrentQueue<string>();
        public int Port { get; }

        public FabReceiver(int port, string unityVersion, string renderer)
        {
            this.unityVersion = unityVersion;
            this.renderer = renderer;
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start(8);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "Unity Fab receiver" };
            thread.Start();
        }

        public void Dispose()
        {
            lock (clientLock)
            {
                if (stopping)
                    return;
                stopping = true;
                listener.Stop();
                activeClient?.Dispose();
            }
            thread.Join(500);
        }

        private void ReceiveLoop()
        {
            while (!stopping)
            {
                try
                {
                    using TcpClient client = listener.AcceptTcpClient();
                    lock (clientLock)
                    {
                        if (stopping)
                            return;
                        activeClient = client;
                    }
                    string message = ReadMessage(client.GetStream());
                    if (!stopping && message != null)
                        ReceiveExport(message);
                }
                catch (Exception exception) when (exception is IOException or SocketException or
                    InvalidOperationException or FormatException or JsonException or ArgumentException or
                    UnauthorizedAccessException or NotSupportedException)
                {
                    if (!stopping && Errors.Count < 8)
                        Errors.Enqueue("Fab export could not be read. " + exception.Message);
                }
                finally
                {
                    lock (clientLock)
                        activeClient = null;
                }
            }
        }

        private void ReceiveExport(string message)
        {
            var exports = FabProtocol.Parse(message).ToArray();
            if (exports.Length == 0 && Errors.Count < 8)
                Errors.Enqueue("Fab sent an empty export.");
            foreach (FabExport export in exports)
            {
                int received = 0;
                foreach (FabAsset asset in export.Assets)
                {
                    if (Assets.Count >= MaxQueuedAssets)
                        break;
                    Assets.Enqueue(asset);
                    received++;
                }

                bool full = received < export.Assets.Count;
                string feedback = received > 0
                    ? $"Received {received} FBX file(s) in UnityFabBridge."
                    : "Choose FBX in Fab and export again. Unity did not receive a readable FBX file.";
                if (full)
                    feedback = "The Unity receive queue is full. Export the remaining assets again.";
                if ((full || received == 0) && Errors.Count < 8)
                    Errors.Enqueue(feedback);
                Reply(export, received == 0 ? "critical" : full ? "warning" : "success", feedback);
            }
        }

        private static string ReadMessage(NetworkStream stream)
        {
            byte[] buffer = new byte[8192];
            using var json = new MemoryStream();
            var command = new StringBuilder(7);
            var timer = Stopwatch.StartNew();
            int depth = 0;
            bool quoted = false;
            bool escaped = false;
            while (timer.ElapsedMilliseconds < 12000)
            {
                stream.ReadTimeout = (int)Math.Max(1, 12000 - timer.ElapsedMilliseconds);
                int count;
                try { count = stream.Read(buffer, 0, buffer.Length); }
                catch (IOException) when (depth == 0 && command.Length == 0) { return null; }
                if (count == 0)
                    break;

                for (int i = 0; i < count; i++)
                {
                    byte value = buffer[i];
                    if (depth == 0 && value != '{' && value != '[')
                    {
                        if (value == 0 || (command.Length == 0 && char.IsWhiteSpace((char)value)))
                            continue;
                        command.Append((char)value);
                        if (command.ToString().Equals("ping", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] response = Utf8.GetBytes(FabProtocol.PingReply);
                            stream.WriteTimeout = 1000;
                            stream.Write(response, 0, response.Length);
                            command.Clear();
                        }
                        else if (command.ToString().Equals("Bye Fab", StringComparison.OrdinalIgnoreCase))
                            return null;
                        else if (command.Length >= 7)
                            throw new FormatException("Unrecognized Fab socket command.");
                        continue;
                    }

                    if (json.Length >= MaxPayloadBytes)
                        throw new FormatException("Fab export metadata exceeds 8 MB.");
                    json.WriteByte(value);
                    if (quoted)
                    {
                        if (escaped) escaped = false;
                        else if (value == '\\') escaped = true;
                        else if (value == '"') quoted = false;
                    }
                    else if (value == '"') quoted = true;
                    else if (value == '{' || value == '[') depth++;
                    else if ((value == '}' || value == ']') && --depth == 0)
                        return Utf8.GetString(json.GetBuffer(), 0, (int)json.Length);
                }
            }
            if (depth != 0)
                throw new FormatException("The Fab export ended before its JSON message was complete.");
            return null;
        }

        private void Reply(FabExport export, string status, string message)
        {
            if (export.CallbackPort < 1024 || export.CallbackPort > 65535 || export.CallbackPort == Port || stopping)
                return;
            try
            {
                using var client = new TcpClient { SendTimeout = 750 };
                if (!client.ConnectAsync(IPAddress.Loopback, export.CallbackPort).Wait(750))
                    return;
                string json = JsonConvert.SerializeObject(new
                {
                    status, message, id = export.Id, path = export.Path, app_name = "unity",
                    app_version = unityVersion, plugin_version = FabProtocol.Version, renderer
                });
                byte[] data = Utf8.GetBytes(json + "\0");
                client.GetStream().Write(data, 0, data.Length);
            }
            catch (Exception exception) when (exception is IOException or SocketException or AggregateException)
            {
                // The launcher can close its callback port before the export is queued.
            }
        }
    }
}
