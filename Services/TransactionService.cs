using BlockChainP33.Models;

namespace BlockChainP33.Services
{
    public class TransactionService
    {
        private readonly WalletService _walletService = new WalletService();
        private readonly BalanceService _balanceService = new BalanceService();

        public Transaction CreateTransaction(string from, string to, decimal amount, Wallet wallet, decimal fee = 0)
        {
            var tx = new Transaction(from, to, amount, wallet.PublicKey, fee);
            tx.Signature = wallet.Sign(tx.GetDataToSign());
            var validationResult = ValidateTransaction(tx);
            if (!validationResult.isValid)
            {
                throw new ArgumentException(validationResult.errorMessage);
            }
            return tx;
        }

        // Перевірка самої транзакції (без балансу)
        public (bool isValid, string errorMessage) ValidateTransaction(Transaction transaction)
        {
            if (transaction == null)
                return (false, "Transaction is required.");

            // Coinbase створюється протоколом, підпису в неї немає
            if (transaction.IsCoinbase)
                return (true, string.Empty);

            if (string.IsNullOrWhiteSpace(transaction.From))
                return (false, "Sender address is required.");
            if (string.IsNullOrWhiteSpace(transaction.To))
                return (false, "Recipient address is required.");
            if (transaction.Amount <= 0)
                return (false, "Transaction amount must be greater than zero.");
            if (transaction.Fee < 0)
                return (false, "Transaction fee cannot be negative.");
            // Amount + Fee > MaxValue переписано так, щоб сама перевірка не кидала OverflowException
            if (transaction.Amount > decimal.MaxValue - transaction.Fee)
                return (false, "Transaction amount and fee exceed maximum allowed value.");
            if (transaction.PublicKey == null || transaction.PublicKey.Length == 0)
                return (false, "Public key is required.");
            if (transaction.Signature == null || transaction.Signature.Length == 0)
                return (false, "Signature is required.");

            // Рівень 1: підпис має відповідати даним (змінена сума -> недійсний підпис)
            if (!_walletService.VerifySignature(transaction.GetDataToSign(), transaction.Signature, transaction.PublicKey))
                return (false, "Invalid signature.");

            if (!WalletService.IsValidAddress(transaction.From))
                return (false, "Invalid sender address.");
            if (!WalletService.IsValidAddress(transaction.To))
                return (false, "Invalid recipient address.");

            // Рівень 2: ключ, яким підписано, має належати відправнику From
            if (_walletService.GetAddress(transaction.PublicKey) != transaction.From)
                return (false, "Public key does not match sender address.");

            return (true, string.Empty);
        }

        // Перевірка транзакції разом з балансом. mempool - транзакції, які вже резервують кошти відправника
        public (bool isValid, string errorMessage) ValidateTransactionBalance(Transaction transaction, List<Block> chain, List<Transaction> mempool)
        {
            if (transaction.IsCoinbase)
                return (true, string.Empty);

            var validationResult = ValidateTransaction(transaction);
            if (!validationResult.isValid)
                return validationResult;

            if (!_balanceService.HasSufficientBalance(transaction.From, transaction.Amount + transaction.Fee, chain, mempool))
                return (false, "Insufficient balance for the transaction.");

            return (true, string.Empty);
        }
    }
}