using BlockChainP33.Services;

namespace BlockChainP33.Models
{
    public enum TxStatus { NotFound, Pending, Confirmed }

    public class TransactionLookup
    {
        public TxStatus Status { get; set; }
        public Transaction? Transaction { get; set; }
        public Block? Block { get; set; }
        public int TxIndex { get; set; } = -1;
        public int Confirmations { get; set; }
    }

    public class MerkleProofResponse
    {
        public string Status { get; set; } = "NOT_FOUND";
        public Transaction? Transaction { get; set; }
        public int BlockIndex { get; set; } = -1;
        public string? BlockHash { get; set; }
        public int TxIndex { get; set; } = -1;
        public int Confirmations { get; set; }
        public List<MerkleProofStep> Proof { get; set; } = new();
    }
}