using BlockChainP33.Services;

namespace BlockChainP33.Models
{
    public class Mempool
    {
        //Колекція транзакцій, які ще не потрапили до блоку
        private readonly List<Transaction> _transactions;
        private readonly TransactionService _transactionService;
        //Час додавання кожної транзакції (за Id)
        private readonly Dictionary<string, DateTime> _addedAt = new();
        //Майнінг іде у фоновому потоці, а транзакції додаються з меню
        private readonly object _lock = new object();

        //Термін життя транзакції в мемпулі
        public TimeSpan TransactionTtl { get; set; } = TimeSpan.FromSeconds(60);
        //Скільки транзакцій видалено через прострочення за весь час
        public int TotalExpired { get; private set; }

        public Mempool(TransactionService transactionService)
        {
            _transactions = new List<Transaction>();
            _transactionService = transactionService;
        }

        public int Count
        {
            get { lock (_lock) { return _transactions.Count; } }
        }

        //Копія списку, яку безпечно перебирати, поки інший потік змінює мемпул
        public IReadOnlyList<Transaction> Pending
        {
            get { lock (_lock) { return _transactions.ToList().AsReadOnly(); } }
        }

        public (bool isValid, string errorMessage) AddTransaction(Transaction transaction)
        {
            var validationResult = _transactionService.ValidateTransaction(transaction);
            if (!validationResult.isValid)
            {
                return (false, validationResult.errorMessage);
            }
            lock (_lock)
            {
                if (_transactions.Any(t => t.Id == transaction.Id))
                {
                    return (false, "Transaction already exists in the mempool.");
                }
                _transactions.Add(transaction);
                _addedAt[transaction.Id] = DateTime.UtcNow;
            }
            return (true, null);
        }

        //Майнер бере транзакції з найбільшою комісією
        public List<Transaction> PeekTransactions(int max)
        {
            lock (_lock)
            {
                return _transactions.OrderByDescending(t => t.Fee).Take(max).ToList();
            }
        }

        public void RemoveTransactions(List<Transaction> transactions)
        {
            var idsToRemove = new HashSet<string>(transactions.Select(t => t.Id));
            lock (_lock)
            {
                _transactions.RemoveAll(t => idsToRemove.Contains(t.Id));
                foreach (var id in idsToRemove)
                    _addedAt.Remove(id);
            }
        }

        //Видаляє прострочені транзакції, повертає їх кількість
        public int RemoveExpired()
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var expired = _transactions
                    .Where(t => _addedAt.TryGetValue(t.Id, out var added) && now - added > TransactionTtl)
                    .ToList();

                foreach (var tx in expired)
                {
                    _transactions.Remove(tx);
                    _addedAt.Remove(tx.Id);
                }

                TotalExpired += expired.Count;
                return expired.Count;
            }
        }

        //Скільки транзакція вже чекає в мемпулі
        public TimeSpan GetWaitTime(Transaction tx)
        {
            lock (_lock)
            {
                return _addedAt.TryGetValue(tx.Id, out var added)
                    ? DateTime.UtcNow - added
                    : TimeSpan.Zero;
            }
        }
    }
}