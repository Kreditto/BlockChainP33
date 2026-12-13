using System.Text;

namespace BlockChainP33.Models
{
    public class Transaction
    {
        public string Id { get; set; }
        //Відправник транзакції
        public string From { get; set; }
        //Отримувач транзакції
        public string To { get; set; }
        //Сума транзакції
        public decimal Amount { get; set; }
        //Комісія майнеру (сплачує відправник понад Amount)
        public decimal Fee { get; set; }
        //Дата та час створення транзакції
        public DateTime Timestamp { get; set; }
        //Публічний ключ відправника транзакції
        public byte[] PublicKey { get; set; }
        //Підпис транзакції, створений відправником за допомогою приватного ключа
        public byte[] Signature { get; set; }
        //Чи є транзакція coinbase (винагорода майнеру за блок)
        public bool IsCoinbase { get; set; }

        public Transaction(string from, string to, decimal amount, byte[] publicKey, decimal fee)
        {
            Id = Guid.NewGuid().ToString();
            From = from;
            To = to;
            Amount = amount;
            PublicKey = publicKey;
            Timestamp = DateTime.UtcNow;
            IsCoinbase = false;
            Fee = fee;
        }

        //Coinbase транзакція: винагорода майнеру (нагорода за блок + комісії)
        public static Transaction CreateCoinbaseTransaction(string minerAddress, decimal amount)
        {
            var tx = new Transaction("COINBASE", minerAddress, amount, null, 0);
            tx.IsCoinbase = true;
            return tx;
        }

        //Рядок, з якого рахується хеш транзакції (листок дерева Меркла)
        public string ToRawString()
        {
            return $"{Id}|{From}|{To}|{Amount}|{Fee}|{Timestamp}";
        }

        public override string ToString()
        {
            return $"Transaction ID: {Id}, From: {From}, To: {To}, Amount: {Amount}, Fee: {Fee}, Timestamp: {Timestamp}";
        }

        //Дані, які підписує відправник: тепер включають Fee та Id
        public byte[] GetDataToSign()
        {
            string dataToSign = $"{From}|{To}|{Amount}|{Fee}|{Timestamp}|{Id}";
            return Encoding.UTF8.GetBytes(dataToSign);
        }
    }
}