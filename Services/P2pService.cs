using BlockChainP33.Models;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace BlockChainP33.Services
{
    public class P2pService
    {
        // Скільки чекаємо на відповідь або підключення, інакше нода вважається OFFLINE
        public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(3);

        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private BlockChain _blockChain;
        private readonly TcpListener _listener;
        private readonly int _port;
        private readonly List<PeerInfo> _peers = new();
        private readonly object _peersLock = new object();

        public P2pService(BlockChain blockChain, int port)
        {
            _blockChain = blockChain;
            _port = port;
            _listener = new TcpListener(IPAddress.Any, port);
        }

        // Потрібно, якщо програма замінила ланцюг новим (демо-сценарії)
        public void SetBlockChain(BlockChain blockChain)
        {
            _blockChain = blockChain;
        }

        // Копія списку нод (безпечно перебирати)
        public IReadOnlyList<PeerInfo> Peers
        {
            get { lock (_peersLock) { return _peers.ToList().AsReadOnly(); } }
        }

        public bool AddPeer(string ip, int port)
        {
            lock (_peersLock)
            {
                if (port == _port && (ip == "127.0.0.1" || ip == "localhost"))
                    return false; // себе додавати не потрібно
                if (_peers.Any(p => p.Ip == ip && p.Port == port))
                    return false;
                _peers.Add(new PeerInfo { Ip = ip, Port = port });
                return true;
            }
        }

        // ------------------------------------------------------------ сервер

        public void StartListening()
        {
            _listener.Start();
            Task.Run(ListenAsync);
        }

        private async Task ListenAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[P2P] Listener stopped: {ex.Message}");
                    return;
                }
                // Кожне з'єднання обробляється окремо, щоб повільний клієнт не блокував інших
                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        // Одне повідомлення = один рядок JSON. Якщо є відповідь, вона йде в те саме TCP-з'єднання.
        private async Task HandleClientAsync(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Utf8))
                using (var writer = new StreamWriter(stream, Utf8) { AutoFlush = true })
                {
                    var line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    if (string.IsNullOrWhiteSpace(line))
                        return;

                    var message = JsonSerializer.Deserialize<NetworkMessage>(line);
                    if (message == null)
                        return;

                    var response = ProcessMessage(message);
                    if (response != null)
                        await writer.WriteLineAsync(JsonSerializer.Serialize(response));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\n[P2P] Connection error: {ex.Message}");
            }
        }

        // Універсальний обробник: за Type вирішує, що робити, і за потреби повертає відповідь
        private NetworkMessage? ProcessMessage(NetworkMessage message)
        {
            switch (message.Type)
            {
                case "Block":
                    HandleBlock(message.Data);
                    return null;

                case "PING":
                    Console.WriteLine($"\n[P2P] PING received, replying with PONG.");
                    return CreateMessage("PONG", new { Port = _port, Time = DateTime.UtcNow });

                case "PONG":
                    // Відповідь на PING читає той, хто його надсилав (у тому самому з'єднанні)
                    return null;

                case "GET_CHAIN":
                    // ToList() - копія, щоб майнінг не змінив список під час серіалізації
                    return CreateMessage("CHAIN", _blockChain.Chain.ToList());

                case "CHAIN":
                    HandleChain(message.Data);
                    return null;

                default:
                    Console.WriteLine($"\n[P2P] Unknown message type: {message.Type}");
                    return null;
            }
        }

        private void HandleBlock(JsonElement data)
        {
            var block = data.Deserialize<Block>();
            if (block == null)
            {
                Console.WriteLine("\n[P2P] Received an empty block.");
                return;
            }

            if (_blockChain.TryAddBlock(block, out var error))
                Console.WriteLine($"\n[P2P] Block #{block.Index} received and added to the chain.");
            else
                Console.WriteLine($"\n[P2P] Block #{block.Index} rejected: {error}");
        }


        private void HandleChain(JsonElement data)
        {
            var newChain = data.Deserialize<List<Block>>();
            if (newChain == null)
                return;

            if (_blockChain.TryReplaceChain(newChain))
                Console.WriteLine($"[P2P] Chain replaced. Blocks: {newChain.Count}");
            else
                Console.WriteLine("[P2P] Received chain was not accepted.");
        }

        // ------------------------------------------------------------ клієнт

        private static NetworkMessage CreateMessage<T>(string type, T data)
        {
            return new NetworkMessage
            {
                Type = type,
                Data = JsonSerializer.SerializeToElement(data)
            };
        }

        // Надсилає одне повідомлення вузлу (без очікування відповіді). true, якщо доставлено.
        public async Task<bool> SendMessageAsync<T>(string type, T data, string ipAddress, int port)
        {
            var json = JsonSerializer.Serialize(CreateMessage(type, data));
            using var client = new TcpClient();
            try
            {
                await SendLineAsync(client, json, ipAddress, port).WaitAsync(PingTimeout);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static async Task SendLineAsync(TcpClient client, string json, string ip, int port)
        {
            await client.ConnectAsync(ip, port);
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Utf8) { AutoFlush = true };
            await writer.WriteLineAsync(json);
        }

        // Розсилає повідомлення всім зареєстрованим нодам
        public async Task SendBroadcastAsync<T>(string type, T data)
        {
            var peers = Peers;
            if (peers.Count == 0)
                return;

            var results = await Task.WhenAll(peers.Select(async peer =>
            {
                var ok = await SendMessageAsync(type, data, peer.Ip, peer.Port);
                peer.Status = ok ? PeerInfo.Online : PeerInfo.Offline;
                if (!ok)
                    Console.WriteLine($"[P2P] {peer.Ip}:{peer.Port} is unreachable (OFFLINE).");
                return ok;
            }));

            Console.WriteLine($"[P2P] '{type}' delivered to {results.Count(r => r)}/{peers.Count} peer(s).");
        }

        // ------------------------------------------------------------ PING / PONG

        // Надсилає PING і чекає PONG у тому самому з'єднанні. Не встиг за 3 с або не підключились - OFFLINE.
        public async Task<bool> PingPeerAsync(PeerInfo peer)
        {
            using var client = new TcpClient();
            try
            {
                var latency = await PingExchangeAsync(client, peer).WaitAsync(PingTimeout);
                peer.Status = PeerInfo.Online;
                peer.LatencyMs = latency;
                return true;
            }
            catch
            {
                // Таймаут, відмова в підключенні або відповідь не PONG
                peer.Status = PeerInfo.Offline;
                peer.LatencyMs = null;
                return false;
            }
            finally
            {
                peer.LastChecked = DateTime.Now;
            }
        }

        // Повертає час між надсиланням PING і отриманням PONG у мілісекундах
        private static async Task<double> PingExchangeAsync(TcpClient client, PeerInfo peer)
        {
            await client.ConnectAsync(peer.Ip, peer.Port);
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Utf8) { AutoFlush = true };
            using var reader = new StreamReader(stream, Utf8);

            var request = JsonSerializer.Serialize(CreateMessage("PING", new { Time = DateTime.UtcNow }));

            var stopwatch = Stopwatch.StartNew();
            await writer.WriteLineAsync(request);
            var line = await reader.ReadLineAsync();
            stopwatch.Stop();

            var reply = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<NetworkMessage>(line);
            if (reply == null || reply.Type != "PONG")
                throw new InvalidDataException("Expected PONG.");

            return stopwatch.Elapsed.TotalMilliseconds;
        }

        // Пінгує всі зареєстровані ноди одночасно
        public async Task CheckPeersAsync()
        {
            await Task.WhenAll(Peers.Select(PingPeerAsync));
        }

        // ------------------------------------------------------------ синхронізація

        public async Task SyncChainAsync()
        {
            var peers = Peers;
            if (peers.Count == 0)
            {
                Console.WriteLine("No peers registered.");
                return;
            }

            foreach (var peer in peers)
            {
                using var client = new TcpClient();
                try
                {
                    var response = await RequestChainAsync(client, peer)
                        .WaitAsync(TimeSpan.FromSeconds(10));

                    if (response?.Type == "CHAIN")
                        ProcessMessage(response);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[P2P] Sync with {peer.Ip}:{peer.Port} failed: {ex.Message}");
                }
            }
        }

        // Надсилає GET_CHAIN і читає відповідь у тому самому з'єднанні
        private static async Task<NetworkMessage?> RequestChainAsync(TcpClient client, PeerInfo peer)
        {
            await client.ConnectAsync(peer.Ip, peer.Port);
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Utf8) { AutoFlush = true };
            using var reader = new StreamReader(stream, Utf8);

            await writer.WriteLineAsync(JsonSerializer.Serialize(CreateMessage("GET_CHAIN", "")));
            var line = await reader.ReadLineAsync();

            return string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<NetworkMessage>(line);
        }
    }
}