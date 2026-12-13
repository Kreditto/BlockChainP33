using BlockChainP33.Models;

namespace BlockChainP33.Services
{
    public class BalanceService
    {
        //Баланс адреси = усе отримане мінус усе відправлене (разом з комісіями)
        public decimal GetBalance(string address, List<Block> chain)
        {
            decimal balance = 0;
            foreach (var block in chain)
            {
                foreach (var transaction in block.Transactions)
                {
                    if (transaction.From == address)
                    {
                        balance -= transaction.Amount + transaction.Fee;
                    }
                    if (transaction.To == address)
                    {
                        balance += transaction.Amount;
                    }
                }
            }
            return balance;
        }

        //amount - уже повна вартість (сума + комісія); mempool - транзакції, що резервують кошти
        public bool HasSufficientBalance(string address, decimal amount, List<Block> chain, List<Transaction> mempool)
        {
            var balance = GetBalance(address, chain);
            foreach (var transaction in mempool)
            {
                if (transaction.From == address)
                {
                    balance -= transaction.Amount + transaction.Fee;
                }
            }
            return balance >= amount;
        }

        public bool HasSufficientBalance(string address, decimal amount, List<Block> chain)
        {
            return HasSufficientBalance(address, amount, chain, new List<Transaction>());
        }
    }
}