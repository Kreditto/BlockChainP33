using BlockChainP33.Models;
using BlockChainP33.Services;
using System.Diagnostics;

var blockChainService4 = new BlockChain();
var tempListTransaction = new List<Transaction>();
var transactionService = new TransactionService();
var walletService = new WalletService();
var balanceService = new BalanceService();
// Окремий сервіс для бенчмарку
var benchmarkMiningService = new MiningService(new HashingService());

var alicewallet = walletService.CreateWallet("Alice");
var bobwallet = walletService.CreateWallet("Bob");
var charliewallet = walletService.CreateWallet("Charlie");

blockChainService4.Mempool.TransactionTtl = TimeSpan.FromSeconds(60);

void MineBlock()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Mining is already in progress in background. Please wait.");
        return;
    }

    var sw = Stopwatch.StartNew();
    blockChainService4.MineBlock(alicewallet.Address, alicewallet.Name);
    sw.Stop();

    var block = blockChainService4.Chain.Last();

    Console.WriteLine($"Block #{block.Index} successfully mined!");
    Console.WriteLine($"   Author:   {block.Author}");
    Console.WriteLine($"   Hash:     {block.Hash}");
    Console.WriteLine($"   Time:     {sw.Elapsed.TotalSeconds:F6} s");
    Console.WriteLine($"   Attempts: {block.Nonce + 1}");

    tempListTransaction.Clear();
}

// Фоновий майнінг: меню залишається доступним, поки шукається хеш
async Task MineBlockInBackgroundAsync(bool parallel)
{
    try
    {
        var sw = Stopwatch.StartNew();
        var miningTask = blockChainService4.MineBlockAsync(alicewallet.Address, alicewallet.Name, parallel);
        Console.WriteLine(parallel
            ? $"Parallel mining started in background ({Environment.ProcessorCount} threads). Menu is still available."
            : "Mining started in background. Menu is still available.");

        await miningTask;
        sw.Stop();

        var block = blockChainService4.Chain.Last();
        Console.WriteLine();
        Console.WriteLine($">>> [Background] Block #{block.Index} mined! Mode: {(parallel ? "parallel" : "single-thread")}");
        Console.WriteLine($">>>   Author: {block.Author}, Difficulty: {block.Difficulty}, Nonce: {block.Nonce}");
        Console.WriteLine($">>>   Time: {sw.Elapsed.TotalSeconds:F3} s");
        Console.WriteLine($">>>   Hash: {block.Hash}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($">>> [Background] Mining error: {ex.Message}");
    }
}

// Тестовий блок з однаковими даними для обох варіантів майнінгу
Block CreateBenchmarkBlock(int round, int difficulty)
{
    return new Block
    {
        Index = round,
        Transactions = new List<Transaction>(),
        PrevHash = $"benchmark-{round}",
        TimeStamp = new DateTime(2026, 1, 1),
        Difficulty = difficulty,
        Author = "Benchmark"
    };
}

// Порівняння звичайного та багатопотокового майнінгу за однакової складності
void RunBenchmark()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Wait until background mining finishes, otherwise the results will be inaccurate.");
        return;
    }

    Console.Write("Enter difficulty (recommended 4-6): ");
    if (!int.TryParse(Console.ReadLine(), out var difficulty) || difficulty < 1 || difficulty > 7)
    {
        Console.WriteLine("Invalid difficulty.");
        return;
    }

    const int rounds = 3;
    int threads = Environment.ProcessorCount;
    decimal totalSingle = 0;
    decimal totalParallel = 0;

    Console.WriteLine($"Benchmark: difficulty {difficulty}, {rounds} rounds, {threads} threads");
    Console.WriteLine(new string('-', 70));

    for (int round = 1; round <= rounds; round++)
    {
        var singleBlock = CreateBenchmarkBlock(round, difficulty);
        benchmarkMiningService.MineBlock(singleBlock, difficulty, showProgress: false);

        var parallelBlock = CreateBenchmarkBlock(round, difficulty);
        benchmarkMiningService.MineBlockParallel(parallelBlock, difficulty, threads, showProgress: false);

        totalSingle += singleBlock.MiningDuration;
        totalParallel += parallelBlock.MiningDuration;

        Console.WriteLine($"Round {round}: single {singleBlock.MiningDuration:F3} s (nonce {singleBlock.Nonce}) | " +
                          $"parallel {parallelBlock.MiningDuration:F3} s (nonce {parallelBlock.Nonce})");
    }

    var avgSingle = totalSingle / rounds;
    var avgParallel = totalParallel / rounds;

    Console.WriteLine(new string('-', 70));
    Console.WriteLine($"Average single-thread: {avgSingle:F3} s");
    Console.WriteLine($"Average parallel:      {avgParallel:F3} s");
    if (avgParallel > 0)
        Console.WriteLine($"Speedup: x{avgSingle / avgParallel:F2}");
}

// Демо dz8
void DemoReservedFunds()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Wait until background mining finishes.");
        return;
    }

    var available = blockChainService4.GetAvailableBalance(alicewallet.Address);
    if (available <= 0)
    {
        Console.WriteLine("Alice has no available coins. Mine a block first (option 1).");
        return;
    }

    var tx1 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, available, alicewallet);
    var r1 = blockChainService4.AddTransaction(tx1);
    Console.WriteLine($"Step 1. Send {available} to Bob: {(r1.isValid ? "added to mempool" : r1.errorMessage)}");
    Console.WriteLine($"        Reserved: {blockChainService4.GetReservedAmount(alicewallet.Address)}, available: {blockChainService4.GetAvailableBalance(alicewallet.Address)}");
    var tx2 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, 1, alicewallet);
    var r2 = blockChainService4.AddTransaction(tx2);
    Console.WriteLine($"Step 2. Send 1 more: {(r2.isValid ? "!!! ACCEPTED (bad)" : "Rejected: " + r2.errorMessage)}");
    var ttl = (int)blockChainService4.Mempool.TransactionTtl.TotalSeconds;
    Console.WriteLine($"Step 3. Waiting {ttl + 1} s for tx1 to expire...");
    for (int s = 1; s <= ttl + 1; s++)
    {
        Thread.Sleep(1000);
        if (s % 10 == 0)
            Console.WriteLine($"        ...{s} s (tx1 waiting {blockChainService4.Mempool.GetWaitTime(tx1).TotalSeconds:F0} s)");
    }
    var tx3 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, 1, alicewallet);
    var r3 = blockChainService4.AddTransaction(tx3);
    Console.WriteLine($"Step 4. Send 1 again: {(r3.isValid ? "added to mempool" : "!!! Rejected: " + r3.errorMessage)}");
    Console.WriteLine($"        Expired removed in total: {blockChainService4.Mempool.TotalExpired}");
}

while (true)
{
    Console.WriteLine("Select an option:");
    Console.WriteLine("1. Mine Block");
    Console.WriteLine("2. Add Transaction");
    Console.WriteLine("3. Display Chain");
    Console.WriteLine("4. Display Transactions");
    Console.WriteLine("5. Validate Chain");
    Console.WriteLine("6. Add 20 Blocks");
    Console.WriteLine("7. Display Wallet Balances");
    Console.WriteLine("8. Print Transaction History");
    Console.WriteLine("9. Exit");
    Console.WriteLine("11. Mine Block Async (background)");
    Console.WriteLine("12. Mine Block Async Parallel (background)");
    Console.WriteLine("13. Benchmark: single vs parallel");
    Console.WriteLine("14. Demo L1: tamper amount");
    Console.WriteLine("15. Demo L2: forge sender (Bob signs as Alice)");
    Console.WriteLine("16. Mining Statistics");
    Console.WriteLine("17. Demo: reserved funds + expiry");
    var enter = Console.ReadLine();

    try
    {
        switch (enter)
        {
            case "1":
                MineBlock();
                break;
            case "2":
                {
                    var transaction = transactionService.CreateTransaction(
                        alicewallet.Address,
                        bobwallet.Address,
                        10,
                        alicewallet);
                    // Новий метод: чистить прострочені, перевіряє підпис і баланс з урахуванням резерву
                    var addResult = blockChainService4.AddTransaction(transaction);

                    if (addResult.isValid)
                    {
                        Console.WriteLine("Transaction added to mempool.");
                    }
                    else
                    {
                        Console.WriteLine($"Transaction rejected: {addResult.errorMessage}");
                    }
                    break;
                }
            case "3":
                DisplayService.DisplayChain(blockChainService4);
                break;
            case "4":
                {
                    var removedNow = blockChainService4.Mempool.RemoveExpired();
                    var pending = blockChainService4.Mempool.Pending;
                    var ttlSeconds = blockChainService4.Mempool.TransactionTtl.TotalSeconds;
                    Console.WriteLine($"Pending transactions: {pending.Count} (removed now: {removedNow}, expired total: {blockChainService4.Mempool.TotalExpired})");
                    foreach (var pt in pending)
                    {
                        var wait = blockChainService4.Mempool.GetWaitTime(pt);
                        Console.WriteLine($"  {pt.From} -> {pt.To}, {pt.Amount} | waiting {wait.TotalSeconds:F0} s / {ttlSeconds:F0} s");
                    }
                    break;
                }
            case "5":
                {
                    var isValid = blockChainService4.IsChainValid();
                    Console.WriteLine($"Is chain valid? {isValid}");
                    break;
                }
            case "6":
                for (int i = 0; i < 20; i++)
                {
                    MineBlock();
                }
                break;
            case "7":
                Console.WriteLine("Wallet Balances:");
                Console.WriteLine($"Bob: {balanceService.GetBalance(bobwallet.Address, blockChainService4.Chain)}");
                Console.WriteLine($"Alice: {balanceService.GetBalance(alicewallet.Address, blockChainService4.Chain)}");
                Console.WriteLine($"Charlie: {balanceService.GetBalance(charliewallet.Address, blockChainService4.Chain)}");
                Console.WriteLine($"Alice reserved: {blockChainService4.GetReservedAmount(alicewallet.Address)}, available: {blockChainService4.GetAvailableBalance(alicewallet.Address)}");
                break;
            case "8":
                DisplayService.PrintTransactionHistory(blockChainService4, alicewallet);
                break;
            case "9":
                return;
            case "11":
            case "12":
                if (blockChainService4.IsMining)
                {
                    Console.WriteLine("Mining is already in progress. Please wait.");
                    break;
                }
                _ = MineBlockInBackgroundAsync(parallel: enter == "12");
                break;
            case "13":
                RunBenchmark();
                break;
            case "14":
                {
                    var tx = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, 10, alicewallet);
                    Console.WriteLine("Signed transaction for 10 coins. Tampering amount -> 1000...");
                    tx.Amount = 1000;
                    var r = blockChainService4.Mempool.AddTransaction(tx);
                    Console.WriteLine(r.isValid ? "!!! ACCEPTED (bad)" : $"Rejected: {r.errorMessage}");
                    break;
                }
            case "15":
                {
                    // From = Alice, але ключ і підпис Боба
                    var forged = new Transaction(alicewallet.Address, bobwallet.Address, 10, bobwallet.PublicKey);
                    forged.Signature = bobwallet.Sign(forged.GetDataToSign());
                    var r = blockChainService4.Mempool.AddTransaction(forged);
                    Console.WriteLine(r.isValid ? "!!! ACCEPTED (bad)" : $"Rejected: {r.errorMessage}");
                    break;
                }
            case "16":
                {
                    var coinbaseTxs = blockChainService4.Chain
                        .SelectMany(b => b.Transactions)
                        .Count(t => t.IsCoinbase);

                    Console.WriteLine("Mining statistics:");
                    Console.WriteLine($"  Blocks mined (without genesis): {blockChainService4.Chain.Count - 1}");
                    Console.WriteLine($"  Coinbase transactions: {coinbaseTxs}");
                    Console.WriteLine($"  Total coins created: {blockChainService4.GetTotalCoinsCreated()}");
                    Console.WriteLine($"  Next block reward: {blockChainService4.GetCurrentReward()}");
                    break;
                }
            case "17":
                DemoReservedFunds();
                break;
            default:
                Console.WriteLine("Invalid option. Please try again.");
                break;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error: {ex.Message}");
    }

    Console.WriteLine();
    Console.WriteLine("Press Enter to continue...");
    Console.ReadLine();
}