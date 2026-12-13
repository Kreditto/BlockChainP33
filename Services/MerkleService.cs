using BlockChainP33.Models;

namespace BlockChainP33.Services
{
    public class MerkleService
    {
        private readonly HashingService _hashingService = new HashingService();

        // Усі рівні дерева: [0] - хеші транзакцій (листки), останній - корінь.
        // Непарний останній вузол піднімається на рівень вище без змін.
        public List<List<string>> BuildLevels(List<Transaction> transactions)
        {
            var levels = new List<List<string>>();
            if (transactions == null || transactions.Count == 0)
                return levels;

            var current = transactions.Select(t => _hashingService.ComputeHash(t.ToRawString())).ToList();
            levels.Add(current);

            while (current.Count > 1)
            {
                var next = new List<string>();
                for (int i = 0; i < current.Count; i += 2)
                {
                    if (i + 1 < current.Count)
                        next.Add(_hashingService.ComputeHash(current[i] + current[i + 1]));
                    else
                        next.Add(current[i]);
                }
                levels.Add(next);
                current = next;
            }
            return levels;
        }

        public string ComputeMerkleRoot(List<Transaction> transactions)
        {
            var levels = BuildLevels(transactions);
            return levels.Count == 0 ? string.Empty : levels[^1][0];
        }

        // Доказ для транзакції з позицією index: хеші "сусідів" знизу догори.
        // Для однієї транзакції дерево складається з одного вузла, тож доказ порожній.
        public List<MerkleProofStep> BuildProof(List<Transaction> transactions, int index)
        {
            if (index < 0 || index >= transactions.Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            var levels = BuildLevels(transactions);
            var proof = new List<MerkleProofStep>();
            int position = index;

            for (int level = 0; level < levels.Count - 1; level++)
            {
                var nodes = levels[level];
                bool isRightNode = position % 2 == 1;
                int siblingIndex = isRightNode ? position - 1 : position + 1;

                // Якщо сусіда немає (непарний останній вузол), вузол піднявся без змін - кроку немає
                if (siblingIndex < nodes.Count)
                    proof.Add(new MerkleProofStep { Hash = nodes[siblingIndex], IsLeft = isRightNode });

                position /= 2;
            }
            return proof;
        }

        // Перераховує корінь з хеша транзакції та доказу й порівнює з MerkleRoot блоку
        public bool VerifyProof(Transaction transaction, List<MerkleProofStep> proof, string merkleRoot)
        {
            var hash = _hashingService.ComputeHash(transaction.ToRawString());
            foreach (var step in proof)
            {
                hash = step.IsLeft
                    ? _hashingService.ComputeHash(step.Hash + hash)
                    : _hashingService.ComputeHash(hash + step.Hash);
            }
            return hash == merkleRoot;
        }
    }
}