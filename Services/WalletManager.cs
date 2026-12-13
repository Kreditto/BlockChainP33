using BlockChainP33.Models;

namespace BlockChainP33.Services
{
    public class WalletManager
    {
        private readonly WalletService _walletService = new WalletService();
        private readonly List<Wallet> _wallets = new List<Wallet>();

        public IReadOnlyList<Wallet> Wallets => _wallets;
        public Wallet? Active { get; private set; }

        // Створює новий гаманець; перший створений стає активним
        public Wallet Create(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) { throw new ArgumentException("Wallet name is required."); }

            var wallet = _walletService.CreateWallet(name.Trim());
            _wallets.Add(wallet);
            Active ??= wallet;

            return wallet;
        }

        // Вибір активного гаманця за номером у списку
        public bool SetActive(int number)
        {
            if (number < 1 || number > _wallets.Count) { return false; }
            Active = _wallets[number - 1];

            return true;
        }



        // (відновлення зі збереженого стану)
        public void Add(Wallet wallet) => _wallets.Add(wallet);

        public bool SetActiveByAddress(string address)
        {
            var wallet = _wallets.FirstOrDefault(w => w.Address == address);
            if (wallet == null) { return false; }
            Active = wallet;
            return true;
        }
    }
}