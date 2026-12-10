using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace BlockChainP33.Services
{
    public class MiningService
    {
        private readonly HashingService _hashingService;

        public MiningService(HashingService hashingService)
        {
            _hashingService = new HashingService();
            _hashingService = hashingService;
        }

        public void MineBlock(Block block, int difficulty)
        {
            // Створюємо рядок з нулями для порівняння з хешем
            var target = new string('0', difficulty); //"0000" для складності 4
            // Генеруємо хеш блоку, поки він не починається з потрібної кількості нулів
            var startTime = Stopwatch.StartNew();
            while (true)
            {
                block.Hash = _hashingService.ComputeBlockHash(block);
                if (block.Hash.Substring(0, difficulty) == target)
                {
                    startTime.Stop();
                    block.MiningDuration = (decimal)startTime.Elapsed.TotalSeconds;
                    break;
                }
                block.Nonce++;

                if (block.Nonce % 100000 == 0)
                {
                    Console.WriteLine($"Mining... Current Nonce: {block.Nonce}, Current Hash: {block.Hash}");
                }
            }
        }
    }
}
