using BlockChainP33;
using BlockChainP33.Models;
using BlockChainP33.Services;
using System.Diagnostics;

var blockChainService4 = new BlockChain();
var tempListTransaction = new List<Transaction>();
var transactionService = new TransactionService();
var walletService = new WalletService();
var balanceService = new BalanceService();

var alicewallet = walletService.CreateWallet("Alice");
var bobwallet = walletService.CreateWallet("Bob");
var charliewallet = walletService.CreateWallet("Charlie");

void MineBlock()
{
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
    Console.WriteLine("10 author test)");
    var enter = Console.ReadLine();

    try
    {
        switch (enter)
        {
            case "1":
                MineBlock();
                break;
            case "2":
                var transaction = transactionService.CreateTransaction(
                    alicewallet.Address,
                    bobwallet.Address,
                    10,
                    alicewallet);
                var addResult = blockChainService4.Mempool.AddTransaction(transaction);

                if (addResult.isValid)
                {
                    Console.WriteLine("Transaction added to mempool.");
                }
                else
                {
                    Console.WriteLine($"Transaction rejected: {addResult.errorMessage}");
                }
                break;
            case "3":
                DisplayService.DisplayChain(blockChainService4);
                break;
            case "4":
                DisplayService.DisplayMempool(blockChainService4.Mempool.Pending.ToList());
                break;
            case "5":
                var isValid = blockChainService4.IsChainValid();
                Console.WriteLine($"Is chain valid? {isValid}");
                break;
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
                break;
            case "8":
                DisplayService.PrintTransactionHistory(blockChainService4, alicewallet);
                break;
            case "9":
                return;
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