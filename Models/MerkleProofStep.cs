namespace BlockChainP33.Models
{
    // Один крок доказу Меркла: хеш сусіда та його положення
    public class MerkleProofStep
    {
        public string Hash { get; set; } = string.Empty;
        // true - сусід ліворуч (склеюємо Hash + поточний), false - праворуч (поточний + Hash)
        public bool IsLeft { get; set; }
    }
}