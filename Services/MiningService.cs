using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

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

        //  майнінг з заняття одного потоку
        public void MineBlock(Block block, int difficulty, bool showProgress = true)
        {
            // Створюємо рядок з нулями для порівняння з хешем
            var target = new string('0', difficulty); //"0000" для складності 4
            // Частина даних блоку без Nonce — рахуємо один раз
            var prefix = _hashingService.GetBlockDataPrefix(block);
            // Генеруємо хеш блоку, поки він не починається з потрібної кількості нулів
            var startTime = Stopwatch.StartNew();
            while (true)
            {
                block.Hash = _hashingService.ComputeHashWithNonce(prefix, block.Nonce, block.Difficulty, block.Author);
                if (block.Hash.Substring(0, difficulty) == target)
                {
                    startTime.Stop();
                    block.MiningDuration = (decimal)startTime.Elapsed.TotalSeconds;
                    break;
                }
                block.Nonce++;

                if (showProgress && block.Nonce % 100000 == 0)
                {
                    Console.WriteLine($"Mining... Current Nonce: {block.Nonce}, Current Hash: {block.Hash}");
                }
            }
        }

        // Багатопотоковий майнінг: кожен потік перевіряє свої значення Nonce.
        public void MineBlockParallel(Block block, int difficulty, int threadCount = 0, bool showProgress = true)
        {
            if (threadCount <= 0)
                threadCount = Environment.ProcessorCount;

            var target = new string('0', difficulty);
            var prefix = _hashingService.GetBlockDataPrefix(block);
            long startNonce = block.Nonce;

            var startTime = Stopwatch.StartNew();

            using var cts = new CancellationTokenSource();
            var token = cts.Token;
            var foundLock = new object();
            long foundNonce = -1;
            string foundHash = null;

            var tasks = new Task[threadCount];
            for (int i = 0; i < threadCount; i++)
            {
                int threadIndex = i;
                tasks[i] = Task.Factory.StartNew(() =>
                {
                    long nonce = startNonce + threadIndex;
                    long attempts = 0;

                    while (!token.IsCancellationRequested)
                    {
                        var hash = _hashingService.ComputeHashWithNonce(prefix, nonce, block.Difficulty, block.Author);
                        if (hash.Substring(0, difficulty) == target)
                        {
                            lock (foundLock)
                            {
                                // Зберігаємо тільки перший знайдений результат
                                if (foundHash == null)
                                {
                                    foundHash = hash;
                                    foundNonce = nonce;
                                    cts.Cancel(); // зупиняємо інші потоки
                                }
                            }
                            return;
                        }

                        nonce += threadCount;
                        attempts++;

                        if (showProgress && threadIndex == 0 && attempts % 100000 == 0)
                        {
                            Console.WriteLine($"Mining (parallel, {threadCount} threads)... Thread 0 Nonce: {nonce}");
                        }
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }

            Task.WaitAll(tasks);
            startTime.Stop();

            block.Nonce = foundNonce;
            block.Hash = foundHash;
            block.MiningDuration = (decimal)startTime.Elapsed.TotalSeconds;
        }
    }
}