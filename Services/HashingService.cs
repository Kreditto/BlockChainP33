using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics.Arm;
using System.Security.Cryptography;
using System.Text;

namespace BlockChainP33.Services
{
    public class HashingService
    {
        public string ComputeBlockHash(Block block)
        {
            // Формуємо рядок даних блоку для хешування
            var stringTransactionRaw = string.Concat(block.Transactions.Select(t => t.ToRawString()));
            var blockData = $"{block.Index}{block.PrevHash}{block.TimeStamp}{stringTransactionRaw}{block.Nonce}{block.Difficulty}{block.Author}";
            return ComputeHash(blockData);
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
