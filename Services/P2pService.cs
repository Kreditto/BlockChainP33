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
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private BlockChain _blockChain;
        private readonly TcpListener _listener;
        private readonly int _port;
        private readonly List<PeerInfo> _peers = new();
        private readonly object _peersLock = new object();

        // Блоки (за Hash) і транзакції (за Id), які ця нода вже бачила: захист від нескінченної розсилки
        private readonly HashSet<string> _seenBlocks = new();
        private readonly HashSet<string> _seenTransactions = new();
        private readonly object _seenLock = new object();

        // 1, якщо зараз іде синхронізація ланцюга (щоб кілька блоків поспіль не запускали купу запитів)
        private int _syncInProgress = 0;

        // Спрацьовує, коли в список додано нову ноду (щоб Program зберіг список у файл)
        public event Action? PeersChanged;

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

        // ------------------------------------------------------------ список нод

        // localhost, ::1 та 127.x.x.x -> 127.0.0.1, щоб одна й та сама нода не потрапила у список двічі
        private static string NormalizeIp(string ip)
        {
            ip = (ip ?? string.Empty).Trim();
            if (ip.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return "127.0.0.1";
            if (IPAddress.TryParse(ip, out var parsed))
            {
                if (parsed.IsIPv4MappedToIPv6)
                    parsed = parsed.MapToIPv4();
                if (IPAddress.IsLoopback(parsed))
                    return "127.0.0.1";
                return parsed.ToString();
            }
            return ip;
        }

        // false, якщо це власна адреса, дублікат або некоректні дані
        public bool AddPeer(string ip, int port)
        {
            ip = NormalizeIp(ip);
            if (string.IsNullOrEmpty(ip) || port < 1 || port > 65535)
                return false;

            lock (_peersLock)
            {
                if (port == _port && ip == "127.0.0.1")
                    return false; // себе додавати не потрібно
                if (_peers.Any(p => p.Ip == ip && p.Port == port))
                    return false;
                _peers.Add(new PeerInfo { Ip = ip, Port = port });
            }
            PeersChanged?.Invoke(); // поза lock, щоб не тримати блокування під час запису у файл
            return true;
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
                var remoteIp = NormalizeIp(((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString());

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

                    // Відправник сам повідомив, на якому порту він слухає: запам'ятовуємо його
                    if (message.SenderPort > 0)
                        AddPeer(remoteIp, message.SenderPort);

                    var response = ProcessMessage(message, remoteIp);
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
        private NetworkMessage? ProcessMessage(NetworkMessage message, string remoteIp)
        {
            switch (message.Type)
            {
                case "Block":
                    HandleBlock(message, remoteIp);
                    return null;

                case "Transaction":
                    HandleTransaction(message, remoteIp);
                    return null;

                case "PING":
                    Console.WriteLine($"\n[P2P] PING received, replying with PONG.");
                    return CreateMessage("PONG", new { Port = _port, Time = DateTime.UtcNow });

                case "PONG":
                    // Відповідь на PING читає той, хто його надсилав (у тому самому з'єднанні)
                    return null;

                case "HELLO":      // "я нова нода, ось мій порт": у відповідь віддаємо свій список нод
                case "GET_PEERS":
                    return CreatePeersMessage(remoteIp, message.SenderPort);

                case "PEERS":
                    HandlePeers(message.Data, remoteIp);
                    return null;

                case "GET_CHAIN":
                    // ToList() - копія, щоб майнінг не змінив список під час серіалізації
                    return CreateMessage("CHAIN", _blockChain.Chain.ToList());

                case "CHAIN":
                    HandleChain(message.Data);
                    return null;

                case "GET_MEMPOOL":
                    return CreateMessage("MEMPOOL", _blockChain.Mempool.Pending.ToList());

                case "MEMPOOL":
                    HandleMempool(message.Data);
                    return null;

                case "GET_PROOF":
                    return HandleGetProof(message.Data);

                case "PROOF":
                    return null;

                default:
                    Console.WriteLine($"\n[P2P] Unknown message type: {message.Type}");
                    return null;
            }
        }

        // ------------------------------------------------------------ обробка отриманого

        private void HandleBlock(NetworkMessage message, string remoteIp)
        {
            var block = message.Data.Deserialize<Block>();
            if (block == null || string.IsNullOrEmpty(block.Hash))
            {
                Console.WriteLine("\n[P2P] Received an empty block.");
                return;
            }

            // Цей блок ми вже бачили: не обробляємо і не пересилаємо (так розсилка зупиняється)
            if (HasSeen(_seenBlocks, block.Hash))
                return;

            if (_blockChain.TryAddBlock(block, out var error))
            {
                MarkSeen(_seenBlocks, block.Hash);
                Console.WriteLine($"\n[P2P] Block #{block.Index} received and added to the chain.");
                // Пересилаємо далі всім, крім того, хто нам його надіслав
                _ = SendBroadcastAsync("Block", block, remoteIp, message.SenderPort);
                return;
            }

            Console.WriteLine($"\n[P2P] Block #{block.Index} rejected: {error}");

            // Якщо відправник попереду нас, запитуємо в нього повний ланцюг
            var lastIndex = _blockChain.Chain.Count - 1;
            if (block.Index > lastIndex && message.SenderPort > 0)
                _ = SyncChainFromAsync(new PeerInfo { Ip = remoteIp, Port = message.SenderPort });
        }

        private void HandleTransaction(NetworkMessage message, string remoteIp)
        {
            var tx = message.Data.Deserialize<Transaction>();
            if (tx == null || string.IsNullOrEmpty(tx.Id))
                return;

            if (HasSeen(_seenTransactions, tx.Id))
                return;

            // Той самий шлях перевірки, що й для локальної транзакції: підпис, баланс, резерв
            var result = _blockChain.AddTransaction(tx);
            if (!result.isValid)
            {
                Console.WriteLine($"\n[P2P] Transaction {tx.Id} rejected: {result.errorMessage}");
                return; // недійсні транзакції далі не поширюємо
            }

            MarkSeen(_seenTransactions, tx.Id);
            Console.WriteLine($"\n[P2P] Transaction {tx.Id} received and added to the mempool.");
            _ = SendBroadcastAsync("Transaction", tx, remoteIp, message.SenderPort);
        }

        // Додає нових учасників зі списку, надісланого сусідом. Повертає, скільки справді нових.
        private int HandlePeers(JsonElement data, string senderIp)
        {
            var received = data.Deserialize<List<PeerInfo>>();
            if (received == null)
                return 0;

            int added = 0;
            foreach (var p in received)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Ip))
                    continue;

                var ip = NormalizeIp(p.Ip);
                // "127.0.0.1" у списку сусіда означає ЙОГО комп'ютер, а не наш
                if (ip == "127.0.0.1" && senderIp != "127.0.0.1")
                    ip = senderIp;

                if (AddPeer(ip, p.Port))
                {
                    added++;
                    Console.WriteLine($"\n[P2P] Discovered new peer {ip}:{p.Port}");
                }
            }
            return added;
        }

        private void HandleChain(JsonElement data)
        {
            var newChain = data.Deserialize<List<Block>>();
            if (newChain == null)
                return;

            if (_blockChain.TryReplaceChain(newChain))
                Console.WriteLine($"[P2P] Chain replaced. Blocks: {newChain.Count}");
            else
                Console.WriteLine("[P2P] Received chain was not accepted (it is not heavier than ours, or it is invalid).");
        }

        private void HandleMempool(JsonElement data)
        {
            var transactions = data.Deserialize<List<Transaction>>();
            if (transactions == null)
                return;

            int added = 0;
            foreach (var tx in transactions)
            {
                if (tx == null || string.IsNullOrEmpty(tx.Id))
                    continue;
                if (_blockChain.Mempool.Pending.Any(t => t.Id == tx.Id))
                    continue;

                var result = _blockChain.AddTransaction(tx); // з повною перевіркою
                if (result.isValid)
                {
                    MarkSeen(_seenTransactions, tx.Id);
                    added++;
                }
            }
            Console.WriteLine($"[P2P] Mempool sync: {added} new transaction(s) accepted.");
        }

        // ------------------------------------------------------------ «бачені» блоки й транзакції

        private bool HasSeen(HashSet<string> set, string id)
        {
            lock (_seenLock) { return set.Contains(id); }
        }

        private void MarkSeen(HashSet<string> set, string id)
        {
            lock (_seenLock) { set.Add(id); }
        }

        // ------------------------------------------------------------ клієнт

        private NetworkMessage CreateMessage<T>(string type, T data)
        {
            return new NetworkMessage
            {
                Type = type,
                SenderPort = _port,
                Data = JsonSerializer.SerializeToElement(data)
            };
        }

        // Відповідь зі списком нод (без того, хто питає, бо він і так про себе знає)
        private NetworkMessage CreatePeersMessage(string requesterIp, int requesterPort)
        {
            var list = Peers
                .Where(p => !(p.Ip == requesterIp && p.Port == requesterPort))
                .Select(p => new { p.Ip, p.Port })
                .ToList();
            return CreateMessage("PEERS", list);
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

        // Розсилає повідомлення всім зареєстрованим нодам (крім excludeIp:excludePort, тобто крім того, хто нам його надіслав).
        // Ноди опитуються паралельно, тому недоступна нода не затримує решту.
        public async Task SendBroadcastAsync<T>(string type, T data, string? excludeIp = null, int excludePort = 0)
        {
            var peers = Peers
                .Where(p => !(excludePort > 0 && p.Ip == excludeIp && p.Port == excludePort))
                .ToList();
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

        // Розсилка власного блоку: спершу запам'ятовуємо його, щоб не обробити ще раз, коли він повернеться від сусідів
        public Task BroadcastBlockAsync(Block block)
        {
            MarkSeen(_seenBlocks, block.Hash);
            return SendBroadcastAsync("Block", block);
        }

        public Task BroadcastTransactionAsync(Transaction tx)
        {
            MarkSeen(_seenTransactions, tx.Id);
            return SendBroadcastAsync("Transaction", tx);
        }

        // Запит-відповідь: надсилає повідомлення й читає відповідь у тому самому з'єднанні. null, якщо нода недоступна.
        private async Task<NetworkMessage?> RequestAsync<T>(PeerInfo peer, string type, T data)
        {
            using var client = new TcpClient();
            try
            {
                var response = await RequestExchangeAsync(client, peer, type, data).WaitAsync(RequestTimeout);
                peer.Status = PeerInfo.Online;
                return response;
            }
            catch
            {
                peer.Status = PeerInfo.Offline;
                return null;
            }
        }

        private async Task<NetworkMessage?> RequestExchangeAsync<T>(TcpClient client, PeerInfo peer, string type, T data)
        {
            await client.ConnectAsync(peer.Ip, peer.Port);
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Utf8) { AutoFlush = true };
            using var reader = new StreamReader(stream, Utf8);

            await writer.WriteLineAsync(JsonSerializer.Serialize(CreateMessage(type, data)));
            var line = await reader.ReadLineAsync();

            return string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<NetworkMessage>(line);
        }

        // ------------------------------------------------------------ виявлення нод

        // Обходить відомі ноди: надсилає кожній HELLO (повідомляє про себе) і отримує список її сусідів.
        // Нові знайдені ноди теж опитуються, тому з однієї початкової ноди можна дізнатись про всю мережу.
        public async Task DiscoverPeersAsync()
        {
            var contacted = new HashSet<string>();
            var queue = new Queue<PeerInfo>(Peers);

            while (queue.Count > 0)
            {
                var peer = queue.Dequeue();
                if (!contacted.Add($"{peer.Ip}:{peer.Port}"))
                    continue;

                var knownBefore = Peers.Select(p => $"{p.Ip}:{p.Port}").ToHashSet();

                var response = await RequestAsync(peer, "HELLO", new { Port = _port });
                if (response == null)
                {
                    Console.WriteLine($"[P2P] {peer.Ip}:{peer.Port} is unreachable (OFFLINE), skipping.");
                    continue;
                }

                if (response.Type == "PEERS")
                    HandlePeers(response.Data, peer.Ip);

                foreach (var p in Peers)
                {
                    if (!knownBefore.Contains($"{p.Ip}:{p.Port}"))
                        queue.Enqueue(p);
                }
            }

            Console.WriteLine($"[P2P] Discovery finished. Known peers: {Peers.Count}");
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
        private async Task<double> PingExchangeAsync(TcpClient client, PeerInfo peer)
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

        // ------------------------------------------------------------ Merkle Proof

        private NetworkMessage HandleGetProof(JsonElement data)
        {
            var response = new MerkleProofResponse();
            string? txId = null;
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("TxId", out var p))
                txId = p.GetString();

            var lookup = _blockChain.FindTransaction(txId ?? string.Empty);
            switch (lookup.Status)
            {
                case TxStatus.Pending:
                    response.Status = "PENDING";
                    response.Transaction = lookup.Transaction;
                    break;

                case TxStatus.Confirmed:
                    if (_blockChain.TryGetMerkleProof(txId!, out var block, out var index, out var proof))
                    {
                        response.Status = "CONFIRMED";
                        response.Transaction = block.Transactions[index];
                        response.BlockIndex = block.Index;
                        response.BlockHash = block.Hash;
                        response.TxIndex = index;
                        response.Confirmations = lookup.Confirmations;
                        response.Proof = proof;
                    }
                    break;
            }
            return CreateMessage("PROOF", response);
        }

        public async Task<MerkleProofResponse?> RequestProofAsync(PeerInfo peer, string txId)
        {
            var reply = await RequestAsync(peer, "GET_PROOF", new { TxId = txId });
            if (reply == null || reply.Type != "PROOF")
                return null;
            try { return reply.Data.Deserialize<MerkleProofResponse>(); }
            catch { return null; }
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
                await SyncChainFromAsync(peer);
        }

        // Запитує ланцюг в однієї ноди; приймається, лише якщо він важчий і валідний (TryReplaceChain)
        private async Task SyncChainFromAsync(PeerInfo peer)
        {
            if (Interlocked.Exchange(ref _syncInProgress, 1) == 1)
                return;

            try
            {
                var response = await RequestAsync(peer, "GET_CHAIN", "");
                if (response == null)
                    Console.WriteLine($"[P2P] Sync with {peer.Ip}:{peer.Port} failed: node is unreachable.");
                else if (response.Type == "CHAIN")
                    ProcessMessage(response, peer.Ip);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[P2P] Sync with {peer.Ip}:{peer.Port} failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _syncInProgress, 0);
            }
        }

        // Запитує mempool у всіх нод; кожна транзакція проходить повну перевірку
        public async Task SyncMempoolAsync()
        {
            var peers = Peers;
            if (peers.Count == 0)
            {
                Console.WriteLine("No peers registered.");
                return;
            }

            foreach (var peer in peers)
            {
                var response = await RequestAsync(peer, "GET_MEMPOOL", "");
                if (response == null)
                    Console.WriteLine($"[P2P] Mempool sync with {peer.Ip}:{peer.Port} failed: node is unreachable.");
                else if (response.Type == "MEMPOOL")
                    HandleMempool(response.Data);
            }
        }
    }
}