using BlockChainP33.Services;
using System;
using System.Collections.Generic;
using System.Text;
using System.Transactions;

namespace BlockChainP33.Models
{
    public class Mempool
    {
        //Колекція для зберігання транзакцій, які ще не були додані до блоку

        private readonly List<Transaction> _transactions;
        //Сервіс для роботи з транзакціями, який використовується для перевірки валідності транзакцій перед додаванням їх до мемпулу

        private readonly TransactionService _transactionService;

        //Об'єкт для блокування: майнінг іде у фоновому потоці, а транзакції додаються з меню
        private readonly object _lock = new object();

        public Mempool(TransactionService transactionService)
        {
            _transactions = new List<Transaction>();
            _transactionService = transactionService;
        }

        //Кількість транзакцій у мемпулі
        public int Count
        {
            get { lock (_lock) { return _transactions.Count; } }
        }
        //Повертає копію списку транзакцій, щоб її можна було безпечно перебирати, поки інший потік змінює мемпул
        public IReadOnlyList<Transaction> Pending
        {
            get { lock (_lock) { return _transactions.ToList().AsReadOnly(); } }
        }

        public (bool isValid, string errorMessage) AddTransaction(Transaction transaction)
        {
            //Перевірка валідності транзакції перед додаванням її до мемпулу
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
                //Додавання транзакції до мемпулу
                _transactions.Add(transaction);
            }
            return (true, null);
        }

        public List<Transaction> PeekTransactions(int max)
        {
            lock (_lock)
            {
                return _transactions.Take(max).ToList();
            }
        }

        public void RemoveTransactions(List<Transaction> transactions)
        {
            var idsToRemove = new HashSet<string>(transactions.Select(t => t.Id));
            lock (_lock)
            {
                _transactions.RemoveAll(t => idsToRemove.Contains(t.Id));
            }
        }
    }
}