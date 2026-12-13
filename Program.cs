using BlockChainP33;
using BlockChainP33.Models;
using BlockChainP33.Services;
using System.Diagnostics;
using System.Threading;

var blockChainService4 = new BlockChain();
var tempListTransaction = new List<Transaction>();
var transactionService = new TransactionService();
var walletService = new WalletService();
var balanceService = new BalanceService();
var walletManager = new WalletManager();
// Окремий сервіс для бенчмарку
var benchmarkMiningService = new MiningService(new HashingService());

var alicewallet = walletService.CreateWallet("Alice");
var bobwallet = walletService.CreateWallet("Bob");
var charliewallet = walletService.CreateWallet("Charlie");

// Список гаманців: адреса, підтверджений, зарезервований і доступний баланс
void ListWallets()
{
    if (walletManager.Wallets.Count == 0)
    {
        Console.WriteLine("No wallets yet. Use option 29.");
        return;
    }

    for (int i = 0; i < walletManager.Wallets.Count; i++)
    {
        var w = walletManager.Wallets[i];
        var mark = w == walletManager.Active ? "*" : " ";
        Console.WriteLine($"{mark} {i + 1}. {w.Name}{(w == walletManager.Active ? "  [ACTIVE]" : "")}");
        Console.WriteLine($"     Address:   {w.Address}");
        Console.WriteLine($"     Confirmed: {blockChainService4.GetBalance(w.Address)}");
        Console.WriteLine($"     Reserved:  {blockChainService4.GetReservedAmount(w.Address)}");
        Console.WriteLine($"     Available: {blockChainService4.GetAvailableBalance(w.Address)}");
    }
}

void CreateWalletMenu()
{
    Console.Write("Wallet name: ");
    var wallet = walletManager.Create(Console.ReadLine() ?? string.Empty);
    Console.WriteLine($"Wallet '{wallet.Name}' created. Address: {wallet.Address}");
    if (walletManager.Active == wallet)
    { Console.WriteLine("It is now the active wallet."); }
    SaveWallets();
}

void SelectActiveWalletMenu()
{
    if (walletManager.Wallets.Count == 0)
    {
        Console.WriteLine("No wallets yet. Use option 29.");
        return;
    }

    ListWallets();
    Console.Write("Wallet number: ");
    if (!int.TryParse(Console.ReadLine(), out var number) || !walletManager.SetActive(number))
    {
        Console.WriteLine("Invalid wallet number.");
        return;
    }
    Console.WriteLine($"Active wallet: {walletManager.Active!.Name} ({walletManager.Active.Address})");
    SaveWallets();
}

// ---- P2P: порт цієї ноди та порти інших нод (усі на 127.0.0.1)
int myPort;
while (true)
{
    Console.Write("Enter this node's port (e.g. 5001): ");
    if (int.TryParse(Console.ReadLine(), out myPort) && myPort is > 1024 and < 65536)
        break;
    Console.WriteLine("Invalid port.");
}

// ---- Збереження стану: окремий каталог для кожної ноди (data/node-{порт})
var storage = new NodeStorage(myPort);
Console.WriteLine($"[Storage] Data directory: {storage.DirectoryPath}");

void SaveWallets()
{
    try { storage.SaveWallets(walletManager.Wallets, walletManager.Active); }
    catch (Exception ex) { Console.WriteLine($"[Storage] Could not save wallets: {ex.Message}"); }
}

// Автозбереження: будь-яка зміна стану (у т.ч. отримана від інших нод) одразу пишеться у файли
void SafeSave(string what, Action save)
{
    try { save(); }
    catch (Exception ex) { Console.WriteLine($"[Storage] Could not save {what}: {ex.Message}"); }
}

// Підписує ланцюг на автозбереження (викликається і для нового ланцюга після демо-сценаріїв)
void AttachStorageHandlers(BlockChain bc)
{
    bc.ChainChanged += () =>
    {
        SafeSave("chain", () => storage.SaveChain(bc.Chain.ToList()));
        SafeSave("mempool", () => storage.SaveMempool(bc.Mempool.Pending));
    };
    bc.MempoolChanged += () =>
        SafeSave("mempool", () => storage.SaveMempool(bc.Mempool.Pending));
}

void LoadState()
{
    // Гаманці та активний гаманець
    var loadedWallets = storage.LoadWallets();
    foreach (var w in loadedWallets.Wallets)
        walletManager.Add(w);
    if (loadedWallets.ActiveAddress == null || !walletManager.SetActiveByAddress(loadedWallets.ActiveAddress))
    {
        if (walletManager.Wallets.Count > 0)
            walletManager.SetActive(1);
    }
    Console.WriteLine($"[Storage] Wallets loaded: {walletManager.Wallets.Count}");

    // Блокчейн: застосовується лише після повної перевірки
    var savedChain = storage.LoadChain();
    if (savedChain != null)
    {
        if (blockChainService4.TryLoadChain(savedChain, out var loadError))
        {
            Console.WriteLine($"[Storage] Chain loaded and verified: {blockChainService4.Chain.Count} block(s).");
        }
        else
        {
            Console.WriteLine($"[Storage] Saved chain rejected: {loadError}");
            Console.WriteLine("[Storage] Starting with a new chain; the rejected file is set aside.");
            storage.Quarantine("chain.json");
        }
    }

    // Mempool: кожна транзакція перевіряється заново відносно щойно завантаженого ланцюга
    var savedMempool = storage.LoadMempool();
    if (savedMempool != null)
    {
        var accepted = blockChainService4.RestoreMempool(savedMempool);
        Console.WriteLine($"[Storage] Mempool restored: {accepted}/{savedMempool.Count} transaction(s) passed re-validation.");
    }
}

try { LoadState(); }
catch (Exception ex) { Console.WriteLine($"[Storage] Load failed: {ex.Message}"); }

// Якщо гаманців ще немає, створюємо перший
if (walletManager.Wallets.Count == 0)
{
    var first = walletManager.Create("Wallet 1");
    Console.WriteLine($"Created first wallet '{first.Name}': {first.Address}");
    SaveWallets();
}

var p2pService = new P2pService(blockChainService4, myPort);

// Підписки на автозбереження: після LoadState (щоб відновлення не перезаписало файли) і ДО додавання пирів
AttachStorageHandlers(blockChainService4);
p2pService.PeersChanged += () =>
    SafeSave("peers", () => storage.SavePeers(p2pService.Peers));

try
{
    p2pService.StartListening();
    Console.WriteLine($"Node is listening on port {myPort}.");
}
catch (Exception ex)
{
    Console.WriteLine($"Could not start listening: {ex.Message}");
}

foreach (var savedPeer in storage.LoadPeers())
    p2pService.AddPeer(savedPeer.Ip, savedPeer.Port);
Console.WriteLine($"[Storage] Peers loaded: {p2pService.Peers.Count}");

Console.Write("Bootstrap node (IP:port or just port, empty = none): ");
var bootstrapText = Console.ReadLine() ?? string.Empty;
if (!string.IsNullOrWhiteSpace(bootstrapText))
{
    if (TryParseEndpoint(bootstrapText, out var bootstrapIp, out var bootstrapPort))
        p2pService.AddPeer(bootstrapIp, bootstrapPort);
    else
        Console.WriteLine("Invalid address, bootstrap node ignored.");
}

// Початковий знімок, щоб файли існували одразу
SafeSave("chain", () => storage.SaveChain(blockChainService4.Chain.ToList()));
SafeSave("mempool", () => storage.SaveMempool(blockChainService4.Mempool.Pending));
SafeSave("peers", () => storage.SavePeers(p2pService.Peers));
SaveWallets();

// ---- Підключення до мережі: достатньо однієї початкової ноди
async Task JoinNetworkAsync()
{
    if (p2pService.Peers.Count == 0)
    {
        Console.WriteLine("[P2P] No peers known. The node works standalone (option 27 adds a peer).");
        return;
    }

    Console.WriteLine("[P2P] 1/3 Discovering peers and announcing this node...");
    await p2pService.DiscoverPeersAsync();
    Console.WriteLine("[P2P] 2/3 Syncing blockchain...");
    await p2pService.SyncChainAsync();
    Console.WriteLine("[P2P] 3/3 Syncing mempool...");
    await p2pService.SyncMempoolAsync();
}

await JoinNetworkAsync();

// Переказ з активного гаманця на довільну валідну адресу
void SendFromActiveWallet()
{
    var sender = walletManager.Active;
    if (sender == null)
    {
        Console.WriteLine("No active wallet. Create one (option 29).");
        return;
    }

    Console.WriteLine($"From: {sender.Name} ({sender.Address})");
    Console.WriteLine($"Available: {blockChainService4.GetAvailableBalance(sender.Address)}");

    Console.Write("Recipient address: ");
    var to = (Console.ReadLine() ?? string.Empty).Trim().ToLower();
    if (!WalletService.IsValidAddress(to))
    {
        Console.WriteLine("Invalid address (must be 40 hex characters).");
        return;
    }

    Console.Write("Amount: ");
    if (!decimal.TryParse(Console.ReadLine(), out var amount) || amount <= 0)
    {
        Console.WriteLine("Invalid amount.");
        return;
    }

    Console.Write("Fee: ");
    if (!decimal.TryParse(Console.ReadLine(), out var fee) || fee < 0)
    {
        Console.WriteLine("Invalid fee.");
        return;
    }

    var tx = transactionService.CreateTransaction(sender.Address, to, amount, sender, fee);
    var result = blockChainService4.AddTransaction(tx);
    if (result.isValid)
    {
        Console.WriteLine($"Transaction {tx.Id} added to mempool ({amount} + fee {fee}). Available now: {blockChainService4.GetAvailableBalance(sender.Address)}");
        _ = p2pService.BroadcastTransactionAsync(tx);
    }
    else
    {
        Console.WriteLine($"Transaction rejected: {result.errorMessage}");
    }
}

// Приймає "IP:порт" або просто "порт" (тоді IP = 127.0.0.1)
bool TryParseEndpoint(string text, out string ip, out int port)
{
    ip = "127.0.0.1";
    port = 0;
    var parts = text.Trim().Split(':', StringSplitOptions.TrimEntries);
    if (parts.Length == 1)
        return int.TryParse(parts[0], out port) && port is > 0 and < 65536;
    if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]))
    {
        ip = parts[0];
        return int.TryParse(parts[1], out port) && port is > 0 and < 65536;
    }
    return false;
}

void ShowPeers()
{
    if (p2pService.Peers.Count == 0)
    {
        Console.WriteLine("No peers known.");
        return;
    }
    foreach (var p in p2pService.Peers)
        Console.WriteLine($"  {p.Ip}:{p.Port} - {p.Status}");
    Console.WriteLine($"Total: {p2pService.Peers.Count}");
}

void MineBlock()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Mining is already in progress in background. Please wait.");
        return;
    }

    var miner = walletManager.Active;
    if (miner == null)
    {
        Console.WriteLine("No active wallet. Create one (option 29).");
        return;
    }

    var sw = Stopwatch.StartNew();
    blockChainService4.MineBlock(miner.Address, miner.Name);
    sw.Stop();

    var block = blockChainService4.Chain.Last();

    Console.WriteLine($"Block #{block.Index} successfully mined!");
    Console.WriteLine($"   Author:   {block.Author}");
    Console.WriteLine($"   Reward to: {miner.Name} ({miner.Address})");
    Console.WriteLine($"   Hash:     {block.Hash}");
    Console.WriteLine($"   Time:     {sw.Elapsed.TotalSeconds:F6} s");
    Console.WriteLine($"   Attempts: {block.Nonce + 1}");

    tempListTransaction.Clear();

    // Повідомляємо інші ноди про новий блок
    p2pService.BroadcastBlockAsync(block).GetAwaiter().GetResult();
}

// Фоновий майнінг: меню залишається доступним, поки шукається хеш
async Task MineBlockInBackgroundAsync(bool parallel)
{
    try
    {
        var sw = Stopwatch.StartNew();
        var miner = walletManager.Active;
        if (miner == null)
        {
            Console.WriteLine("No active wallet. Create one (option 29).");
            return;
        }
        var miningTask = blockChainService4.MineBlockAsync(miner.Address, miner.Name, parallel);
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

        await p2pService.BroadcastBlockAsync(block);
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

// Демо: кошти зарезервовані транзакцією в мемпулі -> новий переказ відхилено -> після TTL знову можна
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

    // Крок 1: відправляємо ВСІ доступні монети
    var tx1 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, available, alicewallet);
    var r1 = blockChainService4.AddTransaction(tx1);
    Console.WriteLine($"Step 1. Send {available} to Bob: {(r1.isValid ? "added to mempool" : r1.errorMessage)}");
    Console.WriteLine($"        Reserved: {blockChainService4.GetReservedAmount(alicewallet.Address)}, available: {blockChainService4.GetAvailableBalance(alicewallet.Address)}");

    // Крок 2: пробуємо відправити ще 1 монету, має бути відмова
    var tx2 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, 1, alicewallet);
    var r2 = blockChainService4.AddTransaction(tx2);
    Console.WriteLine($"Step 2. Send 1 more: {(r2.isValid ? "!!! ACCEPTED (bad)" : "Rejected: " + r2.errorMessage)}");

    // Крок 3: чекаємо, поки tx1 прострочиться
    var ttl = (int)blockChainService4.Mempool.TransactionTtl.TotalSeconds;
    Console.WriteLine($"Step 3. Waiting {ttl + 1} s for tx1 to expire...");
    for (int s = 1; s <= ttl + 1; s++)
    {
        Thread.Sleep(1000);
        if (s % 10 == 0)
            Console.WriteLine($"        ...{s} s (tx1 waiting {blockChainService4.Mempool.GetWaitTime(tx1).TotalSeconds:F0} s)");
    }

    // Крок 4: повторюємо переказ, тепер він має пройти
    var tx3 = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, 1, alicewallet);
    var r3 = blockChainService4.AddTransaction(tx3);
    Console.WriteLine($"Step 4. Send 1 again: {(r3.isValid ? "added to mempool" : "!!! Rejected: " + r3.errorMessage)}");
    Console.WriteLine($"        Expired removed in total: {blockChainService4.Mempool.TotalExpired}");
}

// Ім'я гаманця за адресою (для звіту)
string NameOf(string? address)
{
    if (address == null) return "-";
    if (address == alicewallet.Address) return "Alice";
    if (address == bobwallet.Address) return "Bob";
    if (address == charliewallet.Address) return "Charlie";
    return address;
}

// Повний аудит блокчейну з виводом проблем і звіту
void RunAudit()
{
    var report = blockChainService4.AuditBlockchain();

    Console.WriteLine("=== Blockchain Audit ===");
    if (report.IsValid)
    {
        Console.WriteLine("No problems found.");
    }
    else
    {
        Console.WriteLine($"Problems found: {report.Issues.Count}");
        foreach (var issue in report.Issues)
            Console.WriteLine($"  [Block #{issue.BlockIndex}] {issue.Message}");
    }

    Console.WriteLine();
    Console.WriteLine("--- Report ---");
    Console.WriteLine($"Blocks:                 {report.BlockCount}");
    Console.WriteLine($"Transactions (total):   {report.TransactionCount} (coinbase: {report.CoinbaseCount})");
    Console.WriteLine($"Total transferred:      {report.TotalTransferred}");
    Console.WriteLine($"Most active user:       {NameOf(report.TopUserAddress)} ({report.TopUserOperations} operations)");
    Console.WriteLine($"Blockchain check:       {(report.IsValid ? "PASSED" : "FAILED")}");
}

// Для демо підміни Amount у вже створеному блоці
Transaction? tamperedTx = null;
decimal tamperedOriginalAmount = 0;

void TamperAmount()
{
    if (tamperedTx != null)
    {
        Console.WriteLine("A transaction is already tampered. Restore it first (option 20).");
        return;
    }

    var tx = blockChainService4.Chain
        .SelectMany(b => b.Transactions)
        .LastOrDefault(t => !t.IsCoinbase);

    if (tx == null)
    {
        Console.WriteLine("No regular transactions in the chain. Add a transaction (2) and mine a block (1) first.");
        return;
    }

    var block = blockChainService4.Chain.First(b => b.Transactions.Contains(tx));
    tamperedTx = tx;
    tamperedOriginalAmount = tx.Amount;
    tx.Amount = tx.Amount + 1000;
    Console.WriteLine($"Block #{block.Index}, transaction #{block.Transactions.IndexOf(tx)} (Id {tx.Id}): Amount changed {tamperedOriginalAmount} -> {tx.Amount}.");
    Console.WriteLine("Now run option 18 (Audit).");
}

void RestoreAmount()
{
    if (tamperedTx == null)
    {
        Console.WriteLine("Nothing to restore.");
        return;
    }
    tamperedTx.Amount = tamperedOriginalAmount;
    Console.WriteLine($"Amount restored to {tamperedOriginalAmount}.");
    tamperedTx = null;
}

// Economy Audit: баланси, комісії, монети від майнінгу
void RunEconomyAudit()
{
    var wallets = new[] { alicewallet, bobwallet, charliewallet };
    var chain = blockChainService4.Chain;
    var allTx = chain.SelectMany(b => b.Transactions).ToList();

    Console.WriteLine("=== Economy Audit ===");
    decimal sumBalances = 0;
    foreach (var w in wallets)
    {
        var bal = balanceService.GetBalance(w.Address, chain);
        sumBalances += bal;
        Console.WriteLine($"  {w.Name}: {bal}");
    }

    decimal totalFees = allTx.Where(t => !t.IsCoinbase).Sum(t => t.Fee);
    decimal coinbaseTotal = allTx.Where(t => t.IsCoinbase).Sum(t => t.Amount);
    decimal minedWithoutFees = coinbaseTotal - totalFees;

    Console.WriteLine($"Sum of all balances:                    {sumBalances}");
    Console.WriteLine($"Total fees paid:                        {totalFees}");
    Console.WriteLine($"Coins created by mining (without fees): {minedWithoutFees}");
    Console.WriteLine(sumBalances == minedWithoutFees
        ? "Check: OK (balances = mined coins, fees only moved to miners)"
        : "Check: MISMATCH");
}

Wallet PickWallet(string prompt)
{
    Console.Write($"{prompt} (1 - Alice, 2 - Bob, 3 - Charlie): ");
    return Console.ReadLine() switch
    {
        "1" => alicewallet,
        "2" => bobwallet,
        "3" => charliewallet,
        _ => throw new ArgumentException("Unknown wallet.")
    };
}

// Транзакція з довільною сумою та комісією
void CreateCustomTransaction()
{
    var sender = PickWallet("Sender");
    var recipient = PickWallet("Recipient");

    Console.Write("Amount: ");
    if (!decimal.TryParse(Console.ReadLine(), out var amount))
    {
        Console.WriteLine("Invalid amount.");
        return;
    }
    Console.Write("Fee: ");
    if (!decimal.TryParse(Console.ReadLine(), out var fee))
    {
        Console.WriteLine("Invalid fee.");
        return;
    }

    var tx = transactionService.CreateTransaction(sender.Address, recipient.Address, amount, sender, fee);
    var result = blockChainService4.AddTransaction(tx);
    Console.WriteLine(result.isValid
        ? $"Transaction added to mempool ({amount} + fee {fee}). Available now: {blockChainService4.GetAvailableBalance(sender.Address)}"
        : $"Transaction rejected: {result.errorMessage}");
}

// Новий ланцюг, де Alice має рівно target монет (їх змайнено нею самою)
void ResetChainWithAliceFunded(decimal target)
{
    blockChainService4 = new BlockChain();
    p2pService.SetBlockChain(blockChainService4);
    AttachStorageHandlers(blockChainService4);
    tamperedTx = null;

    int guard = 0;
    while (blockChainService4.GetBalance(alicewallet.Address) < target && guard++ < 100)
        blockChainService4.MineBlock(alicewallet.Address, alicewallet.Name);

    var balance = blockChainService4.GetBalance(alicewallet.Address);
    Console.WriteLine($"  Setup: new chain, Alice balance = {balance}");
    if (balance != target)
        Console.WriteLine($"  !!! Alice balance is not {target}. Check _initialReward and halving.");
}

// Надсилає Alice -> Bob, повертає транзакцію, якщо її прийнято в мемпул
Transaction? TrySend(decimal amount, decimal fee)
{
    var tx = transactionService.CreateTransaction(alicewallet.Address, bobwallet.Address, amount, alicewallet, fee);
    var result = blockChainService4.AddTransaction(tx);
    Console.WriteLine($"  Send {amount} + fee {fee}: {(result.isValid ? "added to mempool" : "REJECTED: " + result.errorMessage)}");
    return result.isValid ? tx : null;
}

void RunDoubleSpendScenarios()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Wait until background mining finishes.");
        return;
    }

    // Сценарій 1: кілька транзакцій на весь баланс
    Console.WriteLine("=== Scenario 1: several transactions = the whole balance ===");
    ResetChainWithAliceFunded(50);
    var accepted = new[] { TrySend(19, 1), TrySend(19, 1), TrySend(9, 1) }.Where(t => t != null).ToList();
    var block1 = blockChainService4.MineBlock(charliewallet.Address, charliewallet.Name);
    var confirmed1 = accepted.Count(t => block1.Transactions.Any(x => x.Id == t!.Id));
    var alice1 = blockChainService4.GetBalance(alicewallet.Address);
    Console.WriteLine($"  Block #{block1.Index} mined by Charlie. Confirmed {confirmed1}/3. Alice balance: {alice1}");
    Console.WriteLine(confirmed1 == 3 && alice1 == 0 ? "  Result: OK" : "  Result: FAIL");

    // Сценарій 2: сума двох транзакцій більша за баланс
    Console.WriteLine();
    Console.WriteLine("=== Scenario 2: two transactions exceed the balance ===");
    ResetChainWithAliceFunded(50);
    var first = TrySend(30, 1);
    var second = TrySend(30, 1);
    var block2 = blockChainService4.MineBlock(charliewallet.Address, charliewallet.Name);
    var firstIn = first != null && block2.Transactions.Any(x => x.Id == first.Id);
    Console.WriteLine($"  Block #{block2.Index} mined. First in block: {firstIn}. Alice balance: {blockChainService4.GetBalance(alicewallet.Address)}");
    Console.WriteLine(first != null && second == null && firstIn ? "  Result: OK (second rejected)" : "  Result: FAIL");

    // Сценарій 3: 40 монет + комісія 2 з балансу 50
    Console.WriteLine();
    Console.WriteLine("=== Scenario 3: 40 coins with fee 2 from balance 50 ===");
    ResetChainWithAliceFunded(50);
    var big = TrySend(40, 2);
    var block3 = blockChainService4.MineBlock(charliewallet.Address, charliewallet.Name);
    var bigIn = big != null && block3.Transactions.Any(x => x.Id == big.Id);
    Console.WriteLine($"  Block #{block3.Index} mined. Transaction in block: {bigIn}. Alice balance: {blockChainService4.GetBalance(alicewallet.Address)}, Charlie balance: {blockChainService4.GetBalance(charliewallet.Address)}");
    Console.WriteLine(bigIn ? "  Result: OK" : "  Result: FAIL");

    Console.WriteLine();
    Console.WriteLine("Note: the chain was replaced by the scenario chain. Restart the program for a clean one.");
}

string Short(string hash) => string.IsNullOrEmpty(hash) ? "(empty)" : hash[..8];

// Показує дерево Меркла блоку й довжину доказу для кожної транзакції
void PrintMerkle(Block block)
{
    var levels = blockChainService4.GetMerkleLevels(block);
    Console.WriteLine($"Block #{block.Index}: {block.Transactions.Count} transaction(s) (with coinbase), MerkleRoot {Short(block.MerkleRoot)}");
    for (int l = 0; l < levels.Count; l++)
    {
        var label = levels.Count == 1 ? " (leaf = root)" : l == 0 ? " (leaves)" : l == levels.Count - 1 ? " (root)" : "";
        Console.WriteLine($"  Level {l}{label}: {string.Join("  ", levels[l].Select(Short))}");
    }
    for (int i = 0; i < block.Transactions.Count; i++)
    {
        var t = block.Transactions[i];
        blockChainService4.TryGetMerkleProof(t.Id, out _, out _, out var proof);
        var kind = t.IsCoinbase ? "coinbase" : $"{t.Amount} fee {t.Fee}";
        Console.WriteLine($"  Tx #{i} ({kind}): proof length {proof.Count}, verified: {blockChainService4.VerifyTransactionInChain(t.Id)}");
    }
}

// Рівень 1: maxTransactionsPerBlock = 4, 2, 1 та блок лише з coinbase
void RunMerkleDemo()
{
    if (blockChainService4.IsMining)
    {
        Console.WriteLine("Wait until background mining finishes.");
        return;
    }

    foreach (var max in new[] { 4, 2, 1 })
    {
        Console.WriteLine($"=== maxTransactionsPerBlock = {max} ===");
        ResetChainWithAliceFunded(50);
        blockChainService4.MaxTransactionsPerBlock = max;
        for (int i = 0; i < max; i++)
            TrySend(1, 1);
        var block = blockChainService4.MineBlock(charliewallet.Address, charliewallet.Name);
        PrintMerkle(block);
        Console.WriteLine();
    }

    Console.WriteLine("=== Block with a single transaction (only coinbase) ===");
    ResetChainWithAliceFunded(50);
    var single = blockChainService4.MineBlock(charliewallet.Address, charliewallet.Name);
    PrintMerkle(single);
}

// Рівень 2: перевірка транзакції в ланцюзі через доказ Меркла
void VerifyTransactionMenu()
{
    Console.Write("Block number: ");
    if (!int.TryParse(Console.ReadLine(), out var blockNumber))
    {
        Console.WriteLine("Invalid number.");
        return;
    }
    var block = blockChainService4.Chain.FirstOrDefault(b => b.Index == blockNumber);
    if (block == null)
    {
        Console.WriteLine("No such block.");
        return;
    }

    for (int i = 0; i < block.Transactions.Count; i++)
    {
        var t = block.Transactions[i];
        Console.WriteLine($"  #{i}: {(t.IsCoinbase ? "coinbase" : $"{t.Amount} fee {t.Fee}")} | Id {t.Id}");
    }
    if (block.Transactions.Count == 0)
    {
        Console.WriteLine("Block has no transactions.");
        return;
    }

    Console.Write("Transaction number: ");
    if (!int.TryParse(Console.ReadLine(), out var txNumber) || txNumber < 0 || txNumber >= block.Transactions.Count)
    {
        Console.WriteLine("Invalid number.");
        return;
    }

    var tx = block.Transactions[txNumber];
    var ok = blockChainService4.VerifyTransactionInChain(tx.Id);
    Console.WriteLine(ok
        ? $"VERIFIED: transaction {tx.Id} belongs to the MerkleRoot of block #{block.Index}."
        : $"FAILED: the proof for transaction {tx.Id} does not match the MerkleRoot of block #{block.Index}.");
}

// Перевірка зареєстрованих нод: PING -> PONG, таймаут 3 с, інакше OFFLINE
async Task CheckPeersAsync()
{
    if (p2pService.Peers.Count == 0)
    {
        Console.WriteLine("No peers registered. Use option 27 to add one.");
        return;
    }

    Console.WriteLine($"Pinging {p2pService.Peers.Count} peer(s) (timeout {P2pService.PingTimeout.TotalSeconds:F0} s)...");
    await p2pService.CheckPeersAsync();

    foreach (var peer in p2pService.Peers)
    {
        var latency = peer.Status == PeerInfo.Online ? $", response time {peer.LatencyMs:F2} ms" : string.Empty;
        Console.WriteLine($"  {peer.Ip}:{peer.Port} - {peer.Status}{latency}");
    }
    var online = p2pService.Peers.Count(p => p.Status == PeerInfo.Online);
    Console.WriteLine($"Online: {online}, offline: {p2pService.Peers.Count - online}");
}

void AddPeerMenu()
{
    Console.Write("Peer (IP:port or just port): ");
    if (!TryParseEndpoint(Console.ReadLine() ?? string.Empty, out var ip, out var port))
    {
        Console.WriteLine("Invalid address.");
        return;
    }
    Console.WriteLine(p2pService.AddPeer(ip, port)
        ? $"Peer {ip}:{port} added."
        : "Peer already exists (or it is this node).");
}

void PrintTx(Transaction t)
{
    Console.WriteLine($"  Id:     {t.Id}");
    if (t.IsCoinbase)
        Console.WriteLine($"  Type:   coinbase, To: {t.To}, Amount: {t.Amount}");
    else
        Console.WriteLine($"  From:   {t.From}\n  To:     {t.To}\n  Amount: {t.Amount}, Fee: {t.Fee}");
}

// Explorer: пошук за Id у ланцюгу та в mempool
void FindTransactionMenu()
{
    Console.Write("Transaction ID: ");
    var id = (Console.ReadLine() ?? string.Empty).Trim();
    var r = blockChainService4.FindTransaction(id);

    switch (r.Status)
    {
        case TxStatus.NotFound:
            Console.WriteLine("Transaction not found (neither in the chain nor in the mempool).");
            break;
        case TxStatus.Pending:
            PrintTx(r.Transaction!);
            Console.WriteLine("  Status: PENDING (in mempool, not in a block yet), confirmations: 0");
            break;
        case TxStatus.Confirmed:
            PrintTx(r.Transaction!);
            Console.WriteLine("  Status: CONFIRMED");
            Console.WriteLine($"  Block:  #{r.Block!.Index} (position {r.TxIndex}), confirmations: {r.Confirmations}");
            Console.WriteLine($"  Merkle proof check (local): {(blockChainService4.VerifyTransactionInChain(id) ? "VERIFIED" : "FAILED")}");
            break;
    }
}

// Запит Merkle Proof в іншої ноди за Id транзакції + незалежна перевірка за локальним MerkleRoot
async Task RequestProofMenuAsync()
{
    var peers = p2pService.Peers;
    if (peers.Count == 0)
    {
        Console.WriteLine("No peers known. Use option 27.");
        return;
    }
    for (int i = 0; i < peers.Count; i++)
        Console.WriteLine($"  {i + 1}. {peers[i].Ip}:{peers[i].Port} - {peers[i].Status}");

    Console.Write($"Peer number from the list (1-{peers.Count}): ");
    if (!int.TryParse(Console.ReadLine(), out var n) || n < 1 || n > peers.Count)
    {
        Console.WriteLine("Invalid peer number.");
        return;
    }
    var peer = peers[n - 1];

    Console.Write("Transaction ID: ");
    var id = (Console.ReadLine() ?? string.Empty).Trim();
    if (id.Length == 0)
    {
        Console.WriteLine("Empty ID.");
        return;
    }

    var resp = await p2pService.RequestProofAsync(peer, id);
    if (resp == null)
    {
        Console.WriteLine($"Peer {peer.Ip}:{peer.Port} is unreachable or sent an invalid reply.");
        return;
    }

    switch (resp.Status)
    {
        case "NOT_FOUND":
            Console.WriteLine("The peer does not know this transaction.");
            break;
        case "PENDING":
            Console.WriteLine("Transaction is in the peer's mempool: it is not in a block yet, so there is no Merkle proof.");
            break;
        case "CONFIRMED":
            Console.WriteLine($"Peer says: block #{resp.BlockIndex}, position {resp.TxIndex}, confirmations {resp.Confirmations}, proof steps {resp.Proof.Count}.");
            var ok = blockChainService4.VerifyReceivedProof(id, resp.Transaction, resp.Proof,
                resp.BlockIndex, resp.BlockHash, out var msg);
            Console.WriteLine(ok ? $"VERIFIED: {msg}" : $"FAILED: {msg}");
            break;
        default:
            Console.WriteLine($"Unknown status from peer: {resp.Status}");
            break;
    }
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
    Console.WriteLine("18. Blockchain Audit");
    Console.WriteLine("19. Demo: tamper Amount in a mined block");
    Console.WriteLine("20. Demo: restore tampered Amount");
    Console.WriteLine("21. Economy Audit");
    Console.WriteLine("22. Create transaction (custom amount and fee)");
    Console.WriteLine("23. Double-spend scenarios");
    Console.WriteLine("24. Merkle demo (max transactions 4, 2, 1)");
    Console.WriteLine("25. Verify transaction in chain (Merkle proof)");
    Console.WriteLine("26. Check Peers (PING/PONG)");
    Console.WriteLine("27. Add peer");
    Console.WriteLine("28. Sync Chain");
    Console.WriteLine("29. Create wallet");
    Console.WriteLine("30. List wallets (balances)");
    Console.WriteLine("31. Select active wallet");
    Console.WriteLine("32. Send coins (from active wallet)");
    Console.WriteLine("33. Discover peers (HELLO / PEERS)");
    Console.WriteLine("34. Sync chain + mempool");
    Console.WriteLine("35. Show known peers");
    Console.WriteLine("36. Find transaction by ID (explorer)");
    Console.WriteLine("37. Request Merkle proof from peer");
    var enter = Console.ReadLine();

    try
    {
        switch (enter)
        {
            case "1":
                MineBlock();
                break;
            case "2":
                SendFromActiveWallet();
                break;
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
                ListWallets();
                break;
            case "8":
                if (walletManager.Active == null)
                {
                    Console.WriteLine("No active wallet.");
                    break;
                }
                DisplayService.PrintTransactionHistory(blockChainService4, walletManager.Active);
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
                    var forged = new Transaction(alicewallet.Address, bobwallet.Address, 10, bobwallet.PublicKey, 0);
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
            case "18":
                RunAudit();
                break;
            case "19":
                TamperAmount();
                break;
            case "20":
                RestoreAmount();
                break;
            case "21":
                RunEconomyAudit();
                break;
            case "22":
                CreateCustomTransaction();
                break;
            case "23":
                RunDoubleSpendScenarios();
                break;
            case "24":
                RunMerkleDemo();
                break;
            case "25":
                VerifyTransactionMenu();
                break;
            case "26":
                await CheckPeersAsync();
                break;
            case "27":
                AddPeerMenu();
                break;
            case "28":
                await p2pService.SyncChainAsync();
                break;
            case "29":
                CreateWalletMenu();
                break;
            case "30":
                ListWallets();
                break;
            case "31":
                SelectActiveWalletMenu();
                break;
            case "32":
                SendFromActiveWallet();
                break;
            case "33":
                await p2pService.DiscoverPeersAsync();
                break;
            case "34":
                await p2pService.SyncChainAsync();
                await p2pService.SyncMempoolAsync();
                break;
            case "35":
                ShowPeers();
                break;
            case "36":
                FindTransactionMenu();
                break;
            case "37":
                await RequestProofMenuAsync();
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