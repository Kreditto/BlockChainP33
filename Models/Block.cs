using System;
using System.Collections.Generic;
using System.Text;

namespace BlockChainP33.Models
{
    public class Block
    {
        //Нумерація блоку в ланцюжку
        public int Index { get; set; }
        //Автор запису 
        public string Author { get; set; }
        //Хеш блоку
        public string Hash { get; set; }
        //Список транзакцій, які містяться в блоці
        public List<Transaction> Transactions { get; set; }
        //Хеш попереднього блоку
        public string PrevHash { get; set; }
        //Час створення блоку
        public DateTime TimeStamp { get; set; }
        //Число яке використовується для генерації хешу блоку. Змінюючи його, можна змінити хеш блоку.
        public long Nonce { get; set; }
        //Тривалість майнінгу блоку
        public decimal MiningDuration { get; set; }
        public int Difficulty { get; set; }
        //Корінь дерева Меркла: хеш усіх транзакцій блоку
        public string MerkleRoot { get; set; }
    }
}
