using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace BlockChainP33.Services
{
    public class HashingService
    {
        public string ComputeBlockHash(Block block)
        {
            return ComputeHashWithNonce(GetBlockDataPrefix(block), block.Nonce, block.Difficulty, block.Author);
        }

        // Частина рядка, яка не залежить від Nonce - рахуеться один раз перед майнінгом
        public string GetBlockDataPrefix(Block block)
        {
            var stringTransactionRaw = string.Concat(block.Transactions.Select(t => t.ToRawString()));
            return $"{block.Index}{block.PrevHash}{block.TimeStamp}{stringTransactionRaw}";
        }

        // Хеш для конкретного nonce без зміни самого блоку (безпечно для кількох потоків)
        public string ComputeHashWithNonce(string prefix, long nonce, int difficulty, string author)
        {
            return ComputeHash($"{prefix}{nonce}{difficulty}{author}");
        }

        private string ComputeHash(string data)
        {
            // Використовуємо SHA256 для обчислення хешу
            using (var sha256 = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(data);
                var hashBytes = sha256.ComputeHash(bytes);
                return BitConverter.ToString(hashBytes).Replace("-", "").ToLower();
            }
        }
    }
}