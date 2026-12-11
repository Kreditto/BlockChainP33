using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ConstrainedExecution;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BlockChainP33.Services
{
    public class BlockChain
    {
        private int _difficulty = 1;
        public readonly decimal _targetBlockTime = 2; // seconds 10
        public readonly int _adjustEveryNBlocks = 2;
        // ----------------- dz6
        private readonly decimal _initialReward = 50;   // початкова нагорода
        public readonly int _halvingInterval = 5;       // кожні 5 блоків нагорода зменшується вдвічі
        // -----------------
        private readonly int maxTransactionsPerBlock = 5; // Maximum number of transactions per block
        public List<Block> Chain { get; set; }
        private readonly HashingService _hashingService;
        private readonly MiningService _miningService;
        private readonly WalletService _walletService;
        private readonly BalanceService _balanceService;
        public Mempool Mempool { get; private set; }
        private readonly TransactionService _transactionService;

        // 1 — якщо зараз іде фоновий майнінг, 0 — якщо ні
        private int _isMining = 0;
        public bool IsMining => _isMining == 1;

        public BlockChain()
        {
            Chain = new List<Block>();
            _hashingService = new HashingService();
            _miningService = new MiningService(_hashingService);
            _transactionService = new TransactionService();
            Mempool = new Mempool(_transactionService);
            _balanceService = new BalanceService();
            AddGenesisBlock();
        }

        // ----------------- dz6
        public decimal GetCurrentReward()
        {
            // Індекс блоку, який буде змайнений наступним.
            // Генезис (Index = 0) нагороди не має, тому рахуємо від першого реального блоку.
            int nextBlockIndex = Chain.Count;
            int halvings = (nextBlockIndex - 1) / _halvingInterval;

            decimal reward = _initialReward;
            for (int i = 0; i < halvings && reward > 0; i++)
            {
                reward /= 2;
            }
            return reward;
        }

        public void MineBlock(string minerAddress, string author = "Unknown", bool parallel = false)
        {
            var removed = Mempool.RemoveExpired();
            if (removed > 0)
            { Console.WriteLine($"[Mempool] Removed {removed} expired transaction(s) before mining."); }

            var pendingTransactions = Mempool.PeekTransactions(maxTransactionsPerBlock);

            // ----------------- dz6
            var coinbaseTransaction = Transaction.CreateCoinbaseTransaction(
                minerAddress,
                GetCurrentReward());

            pendingTransactions.Insert(0, coinbaseTransaction);
            AddBlock(pendingTransactions, author, parallel);
            Mempool.RemoveTransactions(pendingTransactions);
        }

        // Асинхронний майнінг: пошук хешу виконується у фоні, програма залишається доступною
        public async Task MineBlockAsync(string minerAddress, string author = "Unknown", bool parallel = false)
        {
            // Не дозволяємо запустити два майнінги одночасно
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
                TimeStamp = DateTime.Parse("2023-06-01"),
                Author = "System"
            };
            _miningService.MineBlock(genesisBlock, 1);
            Chain.Add(genesisBlock);
        }

        private void AddBlock(List<Transaction> transactions, string author, bool parallel = false)
        {

            // Перевірка валідності транзакцій перед додаванням блоку
            foreach (var tx in transactions)
            {
                if (tx.IsCoinbase)
                {
                    continue;
                }

                var isValid = _transactionService.ValidateTransaction(tx);
                if (!isValid.isValid)
                    throw new ArgumentException($"Invalid transaction: {isValid.errorMessage}");

                // Враховуємо лише транзакції, які йдуть РАНІШЕ в цьому ж блоці а не весь Mempool, де вже лежить сама tx)
                var earlierInBlock = transactions.TakeWhile(t => t.Id != tx.Id).ToList();
                var balanceCheck = _transactionService.ValidateBalance(tx, Chain, earlierInBlock);
                if (!balanceCheck.isValid)
                    throw new ArgumentException($"Invalid transaction: {balanceCheck.errorMessage}");
            }
            var transactionCopy = new List<Transaction>(transactions);
            //todo Додати перевірку на наявність coinbase транзакції в списку транзакцій.Якщо її немає, створити нову coinbase транзакція для майнера і додати її до списку транзакцій.
            // var coinbaseTransaction Transaction.CreateCoinbaseTransaction(minerAddress, miningReward);
            // transactionCopy. Insert(0,coinbaseTransaction);
            var lastBlock = Chain[Chain.Count - 1];
            var newBlock = new Block
            {
                Index = lastBlock.Index + 1,
                Transactions = transactionCopy,
                PrevHash = lastBlock.Hash,
                TimeStamp = DateTime.Now,
                Difficulty = _difficulty,
                Author = author
            };

            if (parallel)
                _miningService.MineBlockParallel(newBlock, _difficulty);
            else
                _miningService.MineBlock(newBlock, _difficulty);

            Chain.Add(newBlock);
            AdjustDifficulty();
        }


        public bool IsChainValid()
        {
            for (int i = 1; i < Chain.Count; i++)
            {
                var currentBlock = Chain[i];
                var previousBlock = Chain[i - 1];
                // Перевірка хешу поточного блоку
                if (currentBlock.Hash != _hashingService.ComputeBlockHash(currentBlock))
                {
                    return false;
                }
                // Перевірка хешу попереднього блоку
                if (currentBlock.PrevHash != previousBlock.Hash)
                {
                    return false;
                }
                if (currentBlock.Hash.Substring(0, currentBlock.Difficulty) != new string('0', currentBlock.Difficulty))
                {
                    return false;
                }
                // Перевірка підписів в блоках
                foreach (var tx in currentBlock.Transactions)
                {
                    if (!tx.IsCoinbase && !_transactionService.ValidateTransaction(tx).isValid)
                        return false;
                }
            }
            return true;
        }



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

        public decimal GetBalance(string address)
        {
            return _balanceService.GetBalance(address, Chain);
        }

        // Скільки монет створено в усьому блокчейні 
        public decimal GetTotalCoinsCreated()
        {
            return Chain
                .SelectMany(b => b.Transactions)
                .Where(t => t.IsCoinbase)
                .Sum(t => t.Amount);
        }


        public (bool isValid, string errorMessage) AddTransaction(Transaction tx)
        {
            var removed = Mempool.RemoveExpired();
            if (removed > 0)
                Console.WriteLine($"[Mempool] Removed {removed} expired transaction(s) (older than {Mempool.TransactionTtl.TotalSeconds:F0} s).");

            var validation = _transactionService.ValidateTransaction(tx);
            if (!validation.isValid)
                return validation;

            if (!_transactionService.HasSufficientBalance(tx.From, tx.Amount, Chain, Mempool.Pending.ToList()))
                return (false, "Insufficient available balance (part of the funds is reserved by pending transactions).");

            return Mempool.AddTransaction(tx);
        }

        // Сума, зарезервована транзакціями відправника в мемпулі
        public decimal GetReservedAmount(string address)
        {
            return Mempool.Pending.Where(t => t.From == address).Sum(t => t.Amount);
        }

        // Баланс, яким можна розпоряджатись просто зараз
        public decimal GetAvailableBalance(string address)
        {
            return GetBalance(address) - GetReservedAmount(address);
        }


    }
}