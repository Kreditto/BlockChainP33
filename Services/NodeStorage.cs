using BlockChainP33.Models;
using System.Text;
using System.Text.Json;

namespace BlockChainP33.Services
{
    public class NodeStorage
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
        // Збереження може викликатись з різних потоків (майнінг, P2P, меню)
        private readonly object _ioLock = new object();

        public string DirectoryPath { get; }

        public NodeStorage(int port)
        {
            DirectoryPath = Path.Combine(AppContext.BaseDirectory, "data", $"node-{port}");
            Directory.CreateDirectory(DirectoryPath);
        }

        // ------------------------------------------------------------ запис

        public void SaveChain(List<Block> chain) => WriteJson("chain.json", chain);

        public void SaveMempool(IReadOnlyList<Transaction> transactions) => WriteJson("mempool.json", transactions.ToList());

        public void SavePeers(IReadOnlyList<PeerInfo> peers) => WriteJson("peers.json", peers.ToList());

        public void SaveWallets(IReadOnlyList<Wallet> wallets, Wallet? active)
        {
            var file = new WalletsFile
            {
                ActiveAddress = active?.Address,
                Wallets = wallets.Select(w => new WalletData
                {
                    Name = w.Name,
                    Address = w.Address,
                    PublicKey = w.PublicKey,
                    PrivateKey = w.ExportPrivateKey()
                }).ToList()
            };
            WriteJson("wallets.json", file);
        }

        // Спершу пишемо у .tmp, потім підміняємо файл: збій посеред запису не зіпсує робочий файл
        private void WriteJson<T>(string fileName, T data)
        {
            lock (_ioLock)
            {
                var path = Path.Combine(DirectoryPath, fileName);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOptions));
                File.Move(tmp, path, overwrite: true);
            }
        }

        // ------------------------------------------------------------ читання

        public List<Block>? LoadChain()
            => TryReadJson<List<Block>>("chain.json", out var chain) ? chain : null;

        public List<Transaction>? LoadMempool()
            => TryReadJson<List<Transaction>>("mempool.json", out var txs) ? txs : null;

        // Повертає лише справжні гаманці (адреса відповідає ключу, приватний ключ підходить до публічного)
        public (List<Wallet> Wallets, string? ActiveAddress) LoadWallets()
        {
            var result = new List<Wallet>();
            if (!TryReadJson<WalletsFile>("wallets.json", out var file) || file == null)
            { return (result, null); }

            var walletService = new WalletService();
            bool skippedAny = false;

            foreach (var item in file.Wallets ?? new List<WalletData>())
            {
                if (!IsWalletDataValid(item, walletService, out var reason))
                {
                    Console.WriteLine($"[Storage] Wallet '{item?.Name}' skipped: {reason}");
                    skippedAny = true;
                    continue;
                }
                if (result.Any(w => w.Address == item.Address))
                { continue; } // дублікат

                result.Add(new Wallet(item.Name, item.Address, item.PublicKey, item.PrivateKey));
            }

            // Файл буде перезаписано, тому зберігаємо копію оригіналу, щоб нічого не втратити
            if (skippedAny)
            { Quarantine("wallets.json", keepOriginal: true); }

            return (result, file.ActiveAddress);
        }

        public List<PeerInfo> LoadPeers()
        {
            var result = new List<PeerInfo>();
            if (!TryReadJson<List<PeerInfo>>("peers.json", out var saved) || saved == null)
            { return result; }

            foreach (var p in saved)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Ip) || p.Port < 1 || p.Port > 65535)
                { continue; }
                result.Add(new PeerInfo { Ip = p.Ip.Trim(), Port = p.Port }); // статус завжди UNKNOWN
            }
            return result;
        }

        private static bool IsWalletDataValid(WalletData? d, WalletService walletService, out string reason)
        {
            reason = string.Empty;

            if (d == null || string.IsNullOrWhiteSpace(d.Name) || string.IsNullOrWhiteSpace(d.Address)
                || d.PublicKey == null || d.PublicKey.Length == 0
                || d.PrivateKey == null || d.PrivateKey.Length == 0)
            {
                reason = "required fields are missing";
                return false;
            }

            if (walletService.GetAddress(d.PublicKey) != d.Address)
            {
                reason = "address does not match the public key";
                return false;
            }
            try
            {
                var wallet = new Wallet(d.Name, d.Address, d.PublicKey, d.PrivateKey);
                var probe = Encoding.UTF8.GetBytes("key-check");
                var signature = wallet.Sign(probe);
                if (!walletService.VerifySignature(probe, signature, d.PublicKey))
                {
                    reason = "private key does not match the public key";
                    return false;
                }
            }
            catch (Exception ex)
            {
                reason = $"invalid key ({ex.Message})";
                return false;
            }
            return true;
        }

        // false якщо файла немає або він пошкоджений 
        private bool TryReadJson<T>(string fileName, out T? data)
        {
            data = default;
            var path = Path.Combine(DirectoryPath, fileName);
            if (!File.Exists(path))
                return false;

            try
            {
                data = JsonSerializer.Deserialize<T>(File.ReadAllText(path));
                if (data == null)
                    throw new JsonException("file is empty");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Storage] {fileName} is damaged ({ex.Message}). The file is set aside and ignored.");
                Quarantine(fileName);
                data = default;
                return false;
            }
        }

        // Відкладає проблемний файл як <ім'я>.corrupt-<час>, щоб його не перезаписали мовчки
        public void Quarantine(string fileName, bool keepOriginal = false)
        {
            lock (_ioLock)
            {
                var path = Path.Combine(DirectoryPath, fileName);
                if (!File.Exists(path)) { return; }

                var target = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                try
                {
                    if (keepOriginal)
                        File.Copy(path, target, overwrite: true);
                    else
                        File.Move(path, target, overwrite: true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Storage] Could not set {fileName} aside: {ex.Message}");
                }
            }
        }
    }
}