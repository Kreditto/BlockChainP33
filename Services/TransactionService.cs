using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace BlockChainP33.Services
{
    public class TransactionService
    {
        private readonly WalletService _walletService = new WalletService();
        private readonly BalanceService _balanceService = new BalanceService();

        public Transaction CreateTransaction(string from, string to, decimal amount, Wallet wallet)
        {
            var tx = new Transaction(from, to, amount, wallet.PublicKey);
            tx.Signature = wallet.Sign(tx.GetDataToSign());
            var validationResult = ValidateTransaction(tx);
            if (!validationResult.isValid)
            {
                throw new ArgumentException(validationResult.errorMessage);
            }
            return tx;
        }
        public (bool isValid, string errorMessage) ValidateTransaction(Transaction transaction)
        {
            //Перевірка, чи є транзакція coinbase (створена як винагорода за майнінг блоку)
            if (transaction.IsCoinbase)
            {
                return (true, string.Empty); // Coinbase transactions are always valid in terms of balance
            }
            if (string.IsNullOrWhiteSpace(transaction.From))
{
                return (false, "Sender address is required.");
            }
            if (string.IsNullOrWhiteSpace(transaction.To))
            {
                return (false, "Recipient address is required.");
            }
            if (transaction.Amount <= 0)
            {
                return (false, "Transaction amount must be greater than zero.");
            }
            if (transaction.PublicKey == null || transaction.PublicKey.Length == 0)
            {
                return (false, "Public key is required.");
            }
            if (transaction.Signature == null || transaction.Signature.Length == 0)
            {
                return (false, "Signature is required.");
            }
            if (!_walletService.VerifySignature(transaction.GetDataToSign(), transaction.Signature, transaction.PublicKey))
            {
                return (false, "Invalid signature.");
            }
            if (_walletService.GetAddress(transaction.PublicKey) != transaction.From)
            {
                return (false, "Public key does not match sender address.");
            }
            return (true, string.Empty);

        }

        public bool HasSufficientBalance(string address, decimal amount, List<Block> chain, List<Transaction> mempool) //todo Додати перевірку мемпулу транзакцій
        {

            var balance = _balanceService.GetBalance(address, chain);
            foreach (var transaction in mempool)
            {
                if (transaction.From == address)
                {
                    balance -= transaction.Amount; //Враховуємо транзакції з мемпулу, які ще не додані до блокчейну
                }
            }
            return balance >= amount; //Перевіряємо, чи достатньо балансу для здійснення транзакції
        }

        //Метод для перевірки, чи має певна адреса достатньо балансу для здійснення транзакції
        public (bool isValid, string errorMessage) ValidateBalance(Transaction transaction, List<Block> chain, List<Transaction> mempool)
        {
            //Перевірка, чи є транзакція coinbase (створена як винагорода за майнінг блоку)
            if (transaction.IsCoinbase)
            {
                return (true, string.Empty); // Coinbase transactions are always valid in terms of balance
            }

            if (!HasSufficientBalance(transaction.From, transaction.Amount, chain, mempool))
            {
                return (false, "Insufficient balance for the transaction.");
            }

            //Перевірка, чи є транзакція coinbase (створена як винагорода за майнінг блоку)
            var validationResult = ValidateTransaction(transaction);
            if (!validationResult.isValid)
            {
                return validationResult;
            }

            return (true, string.Empty);
        }

    }
}
