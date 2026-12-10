using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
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
        //Дата та час створення транзакції
        public DateTime Timestamp { get; set; }
        //Публічний ключ відправника транзакції
        public byte[] PublicKey { get; set; }
        //Підпис транзакції, створений відправником за допомогою приватного ключа
        public byte[] Signature { get; set; }
        //Властивість, що вказує, чи є транзакція сoinbase (створена як винагорода за майнінг блоку)
        public bool IsCoinbase { get; set; }
        //Властивість, що вказує, чи є транзакція coinbase (створена як винагорода за майнінг блоку)
        public Transaction(string from, string to, decimal amount, byte[] publuckey)
        {
            Id = Guid.NewGuid().ToString();
            From = from;
            To = to;
            Amount = amount;
            PublicKey = publuckey;
            Timestamp = DateTime.Now;
            IsCoinbase = false;
        }
       
        //Статичний метод для створення coinbase транзакції, яка використовується для винагороди майнера за додавання нового блоку до блокчейну
        public static Transaction CreateCoinbaseTransaction(string minerAddress, decimal amount)
        {
            var tx = new Transaction("COINBASE", minerAddress, amount, null);
            tx.IsCoinbase = true;
            return tx;
        }
        
        public string ToRawString()
        {
            return $"{Id}|{From}|{To}|{Amount}|{Timestamp}";
        }

        //Метод для отримання рядкового представлення транзакції у вигляді "Transaction ID: (Id), From: (From), To: (To}, Amount: (Amount), Timestamp: (Timestamp]"
        public override string ToString()
        {
            return $"Transaction ID: {Id}, From: {From}, To: {To}, Amount: {Amount}, Timestamp: {Timestamp}";
        }

        public byte[] GetDataToSign()
        {
            string dataToSign = $"{From}|{To}|{Amount}|{Timestamp}";
            return Encoding.UTF8.GetBytes(dataToSign);
        }

    }
}

