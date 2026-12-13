namespace BlockChainP33.Models
{
    public class WalletData
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public byte[] PublicKey { get; set; } = Array.Empty<byte>();
        public byte[] PrivateKey { get; set; } = Array.Empty<byte>();
    }

    public class WalletsFile
    {
        public string? ActiveAddress { get; set; }
        public List<WalletData> Wallets { get; set; } = new();
    }
}