using BlockChainP33.Models;
using System.Numerics;

namespace BlockChainP33.Services
{
    public class BlockChain
    {
        private int _difficulty = 1;
        public readonly decimal _targetBlockTime = 2; // seconds
        public readonly int _adjustEveryNBlocks = 2;
        private readonly decimal _initialReward = 50;   // початкова нагорода
        public readonly int _halvingInterval = 5;       // кожні 5 блоків нагорода зменшується вдвічі

        // Скільки транзакцій (без coinbase) майнер бере в блок. Можна змінювати для демо дерева Меркла.
        public int MaxTransactionsPerBlock { get; set; } = 5;

        public List<Block> Chain { get; set; }
        private readonly HashingService _hashingService;
        private readonly MiningService _miningService;
        private readonly BalanceService _balanceService;
        private readonly MerkleService _merkleService;
        private readonly TransactionService _transactionService;
        public Mempool Mempool { get; private set; }

        // 1 - якщо зараз іде фоновий майнінг, 0 - якщо ні
        private int _isMining = 0;
        public bool IsMining => _isMining == 1;
        // Сповіщення для збереження стану у файли
        public event Action? ChainChanged;     // змінився ланцюг (і, можливо, mempool)
        public event Action? MempoolChanged;   // змінився тільки mempool

        // Майнінг і приймання блоків від інших вузлів не повинні змінювати ланцюг одночасно
        private readonly object _chainLock = new object();

        public BlockChain()
        {
            Chain = new List<Block>();
            _hashingService = new HashingService();
            _miningService = new MiningService(_hashingService);
            _transactionService = new TransactionService();
            _merkleService = new MerkleService();           // має бути створений ДО генезис-блоку
            Mempool = new Mempool(_transactionService);
            _balanceService = new BalanceService();
            AddGenesisBlock();
        }

        // ---------------------------------------------------------------- нагорода

        public decimal GetCurrentReward()
        {
            return GetRewardForBlockIndex(Chain.Count);
        }

        // Нагорода для блоку з номером nextBlockIndex (генезис, Index = 0, нагороди не має)
        private decimal GetRewardForBlockIndex(int nextBlockIndex)
        {
            int halvings = (nextBlockIndex - 1) / _halvingInterval;

            decimal reward = _initialReward;
            for (int i = 0; i < halvings && reward > 0; i++)
            {
                reward /= 2;
            }
            return reward;
        }

        // ---------------------------------------------------------------- майнінг

        public Block MineBlock(string minerAddress, string author = "Unknown", bool parallel = false)
        {
            lock (_chainLock)
            {
                var block = MineBlockCore(minerAddress, author, parallel);
                ChainChanged?.Invoke();
                return block;
            }
        }

        private Block MineBlockCore(string minerAddress, string author, bool parallel)
        {
            // Перед майнінгом чистимо прострочені транзакції
            var removed = Mempool.RemoveExpired();
            if (removed > 0)
                Console.WriteLine($"[Mempool] Removed {removed} expired transaction(s) before mining.");

            // Беремо транзакції з найбільшою комісією й залишаємо лише ті, що разом не перевищують баланс відправників
            var candidates = Mempool.PeekTransactions(MaxTransactionsPerBlock);
            var selected = new List<Transaction>();
            var rejected = new List<Transaction>();
            foreach (var tx in candidates)
            {
                var check = _transactionService.ValidateTransactionBalance(tx, Chain, selected);
                if (check.isValid)
                {
                    selected.Add(tx);
                }
                else
                {
                    rejected.Add(tx);
                    Console.WriteLine($"[Mempool] Transaction {tx.Id} dropped: {check.errorMessage}");
                }
            }
            if (rejected.Count > 0)
                Mempool.RemoveTransactions(rejected);

            // Майнер отримує нагороду за блок плюс усі комісії
            var totalFee = selected.Sum(tx => tx.Fee);
            var coinbaseTransaction = Transaction.CreateCoinbaseTransaction(minerAddress, GetCurrentReward() + totalFee);

            var blockTransactions = new List<Transaction> { coinbaseTransaction };
            blockTransactions.AddRange(selected);

            var newBlock = AddBlock(blockTransactions, author, parallel);
            Mempool.RemoveTransactions(selected);
            return newBlock;
        }

        // Асинхронний майнінг: пошук хешу виконується у фоні, програма залишається доступною
        public async Task MineBlockAsync(string minerAddress, string author = "Unknown", bool parallel = false)
        {
            if (Interlocked.Exchange(ref _isMining, 1) == 1)
                throw new InvalidOperationException("Mining is already in progress.");

            try
            {
                await Task.Run(() => MineBlock(minerAddress, author, parallel));
            }
            finally
            {
                Interlocked.Exchange(ref _isMining, 0);
            }
        }

        private void AddGenesisBlock()
        {
            var genesisBlock = new Block
            {
                Index = 0,
                Transactions = new List<Transaction>(),
                PrevHash = "0",
                TimeStamp = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                MerkleRoot = _merkleService.ComputeMerkleRoot(new List<Transaction>()),
                Difficulty = _difficulty,
                Author = "System"
            };
            _miningService.MineBlock(genesisBlock, 1);
            Chain.Add(genesisBlock);
        }

        private Block AddBlock(List<Transaction> transactions, string author, bool parallel = false)
        {
            if (!ValidateBlockTransaction(transactions, Chain, out var error))
                throw new InvalidOperationException($"Invalid transactions in the block: {error}");

            var transactionCopy = new List<Transaction>(transactions);
            var lastBlock = Chain[Chain.Count - 1];
            var merkleRoot = _merkleService.ComputeMerkleRoot(transactionCopy);
            var newBlock = new Block
            {
                Index = lastBlock.Index + 1,
                Transactions = transactionCopy,
                PrevHash = lastBlock.Hash,
                TimeStamp = DateTime.UtcNow,
                Difficulty = _difficulty,
                MerkleRoot = merkleRoot,
                Author = author
            };

            if (parallel)
                _miningService.MineBlockParallel(newBlock, _difficulty);
            else
                _miningService.MineBlock(newBlock, _difficulty);

            Chain.Add(newBlock);
            AdjustDifficulty();
            return newBlock;
        }

        // Перевірка набору транзакцій перед створенням блоку
        private bool ValidateBlockTransaction(List<Transaction> transactions, List<Block> chain, out string error)
        {
            error = string.Empty;

            if (transactions == null || transactions.Count == 0
                || transactions.Count > MaxTransactionsPerBlock + 1     // +1 це coinbase
                || transactions.Any(t => t == null))
            {
                error = "Invalid transaction list.";
                return false;
            }

            if (!transactions[0].IsCoinbase || transactions.Count(t => t.IsCoinbase) != 1)
            {
                error = "Block must contain exactly one coinbase transaction, and it must be first.";
                return false;
            }

            var expectedCoinbase = GetRewardForBlockIndex(chain.Count) + transactions.Skip(1).Sum(t => t.Fee);
            if (transactions[0].Amount != expectedCoinbase)
            {
                error = $"Coinbase amount must be {expectedCoinbase} (reward + fees), but is {transactions[0].Amount}.";
                return false;
            }

            foreach (var transaction in transactions.Skip(1))
            {
                if (chain.Any(b => b.Transactions.Any(t => t.Id == transaction.Id)))
                {
                    error = $"Transaction {transaction.Id} is already confirmed in the chain.";
                    return false;
                }

                // Враховуємо лише транзакції, що йдуть ранiше в цьому ж блоці
                // (а не весь Mempool, де вже лежить сама перевірювана транзакція)
                var earlierInBlock = transactions.TakeWhile(t => t.Id != transaction.Id).ToList();
                var result = _transactionService.ValidateTransactionBalance(transaction, chain, earlierInBlock);
                if (!result.isValid)
                {
                    error = result.errorMessage;
                    return false;
                }
            }
            return true;
        }

        // ---------------------------------------------------------------- мемпул і баланси

        // Додавання транзакції: чистимо прострочені, перевіряємо підпис і баланс з урахуванням резерву
        public (bool isValid, string errorMessage) AddTransaction(Transaction tx)
        {
            // Coinbase створює лише майнер усередині блоку, у mempool вона потрапляти не може
            if (tx?.IsCoinbase == true)
                return (false, "Coinbase transactions cannot be added to the mempool.");

            if (tx != null && Chain.Any(b => b.Transactions.Any(t => t.Id == tx.Id)))
                return (false, "Transaction is already confirmed in the chain.");
            
            var removed = Mempool.RemoveExpired();
            if (removed > 0)
                Console.WriteLine($"[Mempool] Removed {removed} expired transaction(s) (older than {Mempool.TransactionTtl.TotalSeconds:F0} s).");

            var validation = _transactionService.ValidateTransaction(tx);
            if (!validation.isValid)
                return validation;

            if (!_balanceService.HasSufficientBalance(tx.From, tx.Amount + tx.Fee, Chain, Mempool.Pending.ToList()))
                return (false, "Insufficient available balance (part of the funds is reserved by pending transactions).");

            var added = Mempool.AddTransaction(tx);
            if (added.isValid)
                MempoolChanged?.Invoke();
            return added;
        }

        public decimal GetBalance(string address)
        {
            return _balanceService.GetBalance(address, Chain);
        }

        // Сума, зарезервована транзакціями відправника в мемпулі
        public decimal GetReservedAmount(string address)
        {
            return Mempool.Pending.Where(t => t.From == address).Sum(t => t.Amount + t.Fee);
        }

        // Баланс, яким можна розпоряджатись просто зараз
        public decimal GetAvailableBalance(string address)
        {
            return GetBalance(address) - GetReservedAmount(address);
        }

        // Скільки монет створено майнінгом (без комісій: комісія лише переходить від відправника до майнера)
        public decimal GetTotalCoinsCreated()
        {
            var txs = Chain.SelectMany(b => b.Transactions).ToList();
            var coinbase = txs.Where(t => t.IsCoinbase).Sum(t => t.Amount);
            var fees = txs.Where(t => !t.IsCoinbase).Sum(t => t.Fee);
            return coinbase - fees;
        }

        // ---------------------------------------------------------------- Merkle

        // Усі рівні дерева Меркла блоку (для показу в консолі)
        public List<List<string>> GetMerkleLevels(Block block)
        {
            return _merkleService.BuildLevels(block.Transactions);
        }

        // Знаходить блок і позицію транзакції за Id та будує доказ Меркла
        public bool TryGetMerkleProof(string txId, out Block block, out int index, out List<MerkleProofStep> proof)
        {
            foreach (var b in Chain)
            {
                var i = b.Transactions.FindIndex(t => t.Id == txId);
                if (i != -1)
                {
                    block = b;
                    index = i;
                    proof = _merkleService.BuildProof(b.Transactions, i);
                    return true;
                }
            }
            block = null;
            index = -1;
            proof = new List<MerkleProofStep>();
            return false;
        }

        // Рівень 2: знаходить транзакцію, будує доказ і перевіряє його проти MerkleRoot блоку
        public bool VerifyTransactionInChain(string txId)
        {
            if (!TryGetMerkleProof(txId, out var block, out var index, out var proof))
                return false; // такої транзакції в ланцюзі немає

            return _merkleService.VerifyProof(block.Transactions[index], proof, block.MerkleRoot);
        }

        // Застосовує ланцюг, завантажений з файлу, ТІЛЬКИ якщо він пройшов усі перевірки
        public bool TryLoadChain(List<Block> loadedChain, out string error)
        {
            lock (_chainLock)
            {
                error = string.Empty;

                if (loadedChain == null || loadedChain.Count == 0)
                {
                    error = "Chain is empty.";
                    return false;
                }

                // Генезис не перевіряється в IsChainValid, тому порівнюємо з нашим відомим вручну
                var genesis = loadedChain[0];
                if (genesis.Hash != Chain[0].Hash
                    || genesis.Hash != _hashingService.ComputeBlockHash(genesis)
                    || genesis.MerkleRoot != Chain[0].MerkleRoot
                    || genesis.Transactions == null || genesis.Transactions.Count != 0)
                {
                    error = "Genesis block does not match the known genesis block.";
                    return false;
                }

                // Повна перевірка кожного блоку: хеш, PoW, зв'язок, MerkleRoot, підписи, баланси, coinbase
                for (int i = 1; i < loadedChain.Count; i++)
                {
                    if (!ValidateBlock(loadedChain[i], loadedChain.Take(i).ToList(), out var blockError))
                    {
                        error = $"Block #{loadedChain[i].Index} is invalid: {blockError}";
                        return false;
                    }
                }

                Chain = new List<Block>(loadedChain);
                _difficulty = Chain[Chain.Count - 1].Difficulty;
                AdjustDifficulty();
                return true;
            }
        }

        // Повторна перевірка збережених транзакцій відносно актуального ланцюга + Повертає, скільки транзакцій прийнято в mempool.
        public int RestoreMempool(IEnumerable<Transaction> saved)
        {
            var confirmedIds = Chain.SelectMany(b => b.Transactions).Select(t => t.Id).ToHashSet();
            int accepted = 0;

            foreach (var tx in saved)
            {
                try
                {
                    if (tx == null || string.IsNullOrEmpty(tx.Id))
                        continue;
                    if (tx.IsCoinbase || confirmedIds.Contains(tx.Id))
                    {
                        Console.WriteLine($"[Storage] Mempool transaction {tx.Id} dropped: coinbase or already confirmed.");
                        continue;
                    }

                    var result = AddTransaction(tx); // підпис + баланс з урахуванням уже відновлених
                    if (result.isValid)
                        accepted++;
                    else
                        Console.WriteLine($"[Storage] Mempool transaction {tx.Id} dropped: {result.errorMessage}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Storage] Mempool transaction skipped: {ex.Message}");
                }
            }
            return accepted;
        }

        // Explorer: пошук по Id в ланцюгу та в mempool
        public TransactionLookup FindTransaction(string txId)
        {
            if (string.IsNullOrWhiteSpace(txId))
                return new TransactionLookup { Status = TxStatus.NotFound };

            var chain = Chain.ToList(); 
            foreach (var b in chain)
            {
                var i = b.Transactions.FindIndex(t => t.Id == txId);
                if (i != -1)
                {
                    return new TransactionLookup
                    {
                        Status = TxStatus.Confirmed,
                        Transaction = b.Transactions[i],
                        Block = b,
                        TxIndex = i,
                        Confirmations = chain[^1].Index - b.Index + 1
                    };
                }
            }

            var pending = Mempool.Pending.FirstOrDefault(t => t.Id == txId);
            if (pending != null)
                return new TransactionLookup { Status = TxStatus.Pending, Transaction = pending };

            return new TransactionLookup { Status = TxStatus.NotFound };
        }

        public bool VerifyReceivedProof(string expectedTxId, Transaction? tx, List<MerkleProofStep>? proof,
                                        int blockIndex, string? peerBlockHash, out string message)
        {
            if (tx == null || proof == null || tx.Id != expectedTxId)
            {
                message = "Peer response is incomplete or contains a different transaction.";
                return false;
            }

            var block = Chain.ToList().FirstOrDefault(b => b.Index == blockIndex);
            if (block == null)
            {
                message = $"Block #{blockIndex} is not in the local chain. Sync the chain (option 34) and try again.";
                return false;
            }
            if (block.Hash != _hashingService.ComputeBlockHash(block))
            {
                message = $"Local block #{blockIndex} is corrupted (hash mismatch).";
                return false;
            }
            if (peerBlockHash != null && peerBlockHash != block.Hash)
            {
                message = $"Block #{blockIndex} hash differs from the peer's (different forks). Sync the chain first.";
                return false;
            }
            if (!_merkleService.VerifyProof(tx, proof, block.MerkleRoot))
            {
                message = "Proof does NOT match the MerkleRoot of the local block.";
                return false;
            }

            message = $"Proof is valid for MerkleRoot of local block #{blockIndex}.";
            return true;
        }
        // ---------------------------------------------------------------- перевірки ланцюга

        // Приймає блок, отриманий від іншого вузла (P2P): перевіряє його і додає в ланцюг
        public bool TryAddBlock(Block block, out string error)
        {
            lock (_chainLock)
            {
                if (!ValidateBlock(block, Chain, out error))
                    return false;

                if (block.Difficulty < _difficulty)
                {
                    error = $"Block difficulty {block.Difficulty} is lower than the current difficulty {_difficulty}.";
                    return false;
                }

                Chain.Add(block);
                Mempool.RemoveTransactions(block.Transactions); // ці транзакції вже підтверджені
                RevalidateMempool();                            // решта могла стати недійсною
                AdjustDifficulty();
                ChainChanged?.Invoke();
                return true;
            }
        }

        // Повна перевірка блоку відносно ланцюга, до якого його додають
        private bool ValidateBlock(Block block, List<Block> chain, out string error)
        {
            error = string.Empty;

            if (block == null || block.Transactions == null || block.Transactions.Count == 0 || chain.Count == 0)
            {
                error = "Invalid block.";
                return false;
            }

            var lastBlock = chain[chain.Count - 1];
            if (block.Index != lastBlock.Index + 1)
            {
                error = $"Unexpected block index {block.Index} (expected {lastBlock.Index + 1}).";
                return false;
            }
            if (block.PrevHash != lastBlock.Hash)
            {
                error = "PreviousHash does not match the last block in the chain.";
                return false;
            }
            if (block.Hash != _hashingService.ComputeBlockHash(block))
            {
                error = "The block's hash is not valid.";
                return false;
            }
            if (block.Difficulty < 1 || block.Hash == null || !block.Hash.StartsWith(new string('0', block.Difficulty)))
            {
                error = "The block does not meet the difficulty requirement.";
                return false;
            }
            if (block.MerkleRoot != _merkleService.ComputeMerkleRoot(block.Transactions))
            {
                error = "MerkleRoot does not match the transactions.";
                return false;
            }
            return ValidateBlockTransaction(block.Transactions, chain, out error);
        }

        // Після нового блоку прибирає з мемпулу транзакції, які вже не пройдуть перевірку
        private void RevalidateMempool()
        {
            var accepted = new List<Transaction>();
            var rejected = new List<Transaction>();
            foreach (var tx in Mempool.Pending)
            {
                // Баланс враховує лише попередні прийняті транзакції (а не саму tx)
                var result = _transactionService.ValidateTransactionBalance(tx, Chain, accepted);
                if (result.isValid)
                    accepted.Add(tx);
                else
                    rejected.Add(tx);
            }
            if (rejected.Count > 0)
                Mempool.RemoveTransactions(rejected);
        }

        // старі виклики IsChainValid() продовжать працювати
        public bool IsChainValid() => IsChainValid(Chain);

        public bool IsChainValid(List<Block> chain)
        {
            for (int i = 1; i < chain.Count; i++)
            {
                if (!ValidateBlock(chain[i], chain.Take(i).ToList(), out _))
                    return false;
            }
            return true;
        }

        public bool TryReplaceChain(List<Block> newChain)
        {
            lock (_chainLock)
            {
                // генезис-блок має збігатися з нашим
                if (newChain == null || newChain.Count == 0 || newChain[0].Hash != Chain[0].Hash)
                    return false;

                // у новому ланцюгу має бути більше роботи
                if (GetChainWork(newChain) <= GetChainWork(Chain))
                    return false;

                if (!IsChainValid(newChain))
                    return false;

                // транзакції з мемпулу і старого ланцюга, яких немає в новому
                var confirmedIds = newChain.SelectMany(b => b.Transactions).Select(t => t.Id).ToHashSet();
                var transactions = Mempool.Pending
                    .Concat(Chain.SelectMany(b => b.Transactions))
                    .Where(t => !t.IsCoinbase && !confirmedIds.Contains(t.Id))
                    .DistinctBy(t => t.Id)
                    .ToList();

                Chain = new List<Block>(newChain);
                // складність має відповідати новому ланцюгу, інакше блоки сусіда можуть відхилятися
                _difficulty = Chain[Chain.Count - 1].Difficulty;
                AdjustDifficulty();

                Mempool.RemoveTransactions(Mempool.Pending.ToList());
                foreach (var tx in transactions)
                    AddTransaction(tx); // з перевіркою підпису та балансу

                ChainChanged?.Invoke();
                return true;
            }
        }
        // Повний аудит ланцюга: замість true/false повертає список проблем з номером блоку
        public AuditReport AuditBlockchain()
        {
            var report = new AuditReport { BlockCount = Chain.Count };
            var seenIds = new Dictionary<string, int>();          // Id транзакції -> блок, де вона вперше зустрілась
            var operations = new Dictionary<string, int>();       // адреса -> кількість операцій

            void AddIssue(int blockIndex, string message) =>
                report.Issues.Add(new AuditIssue { BlockIndex = blockIndex, Message = message });

            for (int i = 0; i < Chain.Count; i++)
            {
                var block = Chain[i];

                // 1. Hash блоку
                if (block.Hash != _hashingService.ComputeBlockHash(block))
                    AddIssue(block.Index, "Hash mismatch: the block header was changed after mining.");

                // 2. MerkleRoot проти реальних транзакцій блоку
                if (block.MerkleRoot != _merkleService.ComputeMerkleRoot(block.Transactions))
                    AddIssue(block.Index, "MerkleRoot mismatch: the transactions do not match the block's Merkle root.");

                if (i > 0)
                {
                    // 3. PreviousHash
                    var previous = Chain[i - 1];
                    if (block.PrevHash != previous.Hash)
                        AddIssue(block.Index, $"PreviousHash does not match the Hash of block #{previous.Index}.");

                    // 4. Proof of Work
                    if (block.Hash == null || !block.Hash.StartsWith(new string('0', block.Difficulty)))
                        AddIssue(block.Index, $"Hash does not meet the difficulty ({block.Difficulty} leading zeros).");
                }

                // 5. Транзакції
                int coinbaseInBlock = 0;
                foreach (var tx in block.Transactions)
                {
                    report.TransactionCount++;

                    // 6. Повторні Id (у різних блоках і в межах одного)
                    if (seenIds.TryGetValue(tx.Id, out var firstBlock))
                        AddIssue(block.Index, $"Duplicate transaction Id {tx.Id} (first seen in block #{firstBlock}).");
                    else
                        seenIds[tx.Id] = block.Index;

                    if (tx.IsCoinbase)
                    {
                        report.CoinbaseCount++;
                        coinbaseInBlock++;
                        continue;
                    }

                    var validation = _transactionService.ValidateTransaction(tx);
                    if (!validation.isValid)
                        AddIssue(block.Index, $"Invalid transaction {tx.Id} ({tx.Amount} from {tx.From} to {tx.To}): {validation.errorMessage}");

                    report.TotalTransferred += tx.Amount;
                    operations[tx.From] = operations.GetValueOrDefault(tx.From) + 1;
                    if (tx.To != tx.From)
                        operations[tx.To] = operations.GetValueOrDefault(tx.To) + 1;
                }

                if (coinbaseInBlock > 1)
                    AddIssue(block.Index, $"Block contains {coinbaseInBlock} coinbase transactions (expected at most 1).");
            }

            var top = operations.OrderByDescending(kv => kv.Value).FirstOrDefault();
            report.TopUserAddress = top.Key;
            report.TopUserOperations = top.Value;
            return report;
        }

        // ---------------------------------------------------------------- складність

        private void AdjustDifficulty()
        {
            var recentBlock = Chain.Where(b => b.Index > 0).TakeLast(_adjustEveryNBlocks).ToList();
            if (recentBlock.Count == 0) return;
            var avgTime = recentBlock.Average(b => b.MiningDuration);
            if (avgTime < _targetBlockTime)
            {
                _difficulty++;
                Console.WriteLine($"Difficulty increased to {_difficulty}");
            }
            else if (avgTime > _targetBlockTime)
            {
                _difficulty = Math.Max(1, _difficulty - 1);
                Console.WriteLine($"Difficulty decreased to {_difficulty}");
            }
        }

        // Сумарна робота, витрачена на ланцюг
        public BigInteger GetChainWork(List<Block> chain)
        {
            BigInteger totalWork = 0;
            foreach (var block in chain)
            {
                totalWork += BigInteger.Pow(16, block.Difficulty);
            }
            return totalWork;
        }

    }

}