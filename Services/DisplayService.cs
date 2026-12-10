using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace BlockChainP33.Services
{
    public class DisplayService
    {
        public static void DisplayChain(BlockChain blockChain)
        {
            foreach (var block in blockChain.Chain)
            {
                Console.WriteLine($"Index: {block.Index}");
                Console.WriteLine($"Author: {block.Author}");
                Console.WriteLine($"Hash: {block.Hash}");
                Console.WriteLine($"PrevHash: {block.PrevHash}");
                Console.WriteLine($"TimeStamp: {block.TimeStamp}");
                Console.WriteLine($"Nonce: {block.Nonce}");
                Console.WriteLine($"Mining Duration: {block.MiningDuration} seconds");
                foreach (var transaction in block.Transactions)
                {
                    Console.WriteLine($"Transaction: From {transaction.From} To {transaction.To} Amount {transaction.Amount}");
                }
                Console.WriteLine(new string('-', 38));
            }
        }

        public static void DisplayMempool(List<Transaction> mempool)
        {
            Console.WriteLine("Pending Transactions in Mempool:");
            foreach (var transaction in mempool)
            {
                Console.WriteLine($"Transaction: From {transaction.From} To {transaction.To} Amount {transaction.Amount}");
            }
        }

        public static void PrintTransactionHistory(BlockChain blockChain, Wallet wallet)
        {
            Console.WriteLine($"Transaction history for {wallet.Name} ({wallet.Address}):");
            Console.WriteLine(new string('-', 38));

            var found = false;

            foreach (var block in blockChain.Chain)
            {
                foreach (var tx in block.Transactions)
                {
                    bool isSender = tx.From == wallet.Address;
                    bool isReceiver = tx.To == wallet.Address;

                    if (!isSender && !isReceiver)
                        continue;

                    string type = tx.IsCoinbase ? "MINING REWARD"
                                : isSender && isReceiver ? "SELF"
                                : isSender ? "SENT"
                                : "RECEIVED";

                    Console.WriteLine($"Block #{block.Index} | {type}");
                    Console.WriteLine($"  ID:     {tx.Id}");
                    Console.WriteLine($"  From:   {tx.From}");
                    Console.WriteLine($"  To:     {tx.To}");
                    Console.WriteLine($"  Amount: {tx.Amount}");
                    Console.WriteLine($"  Time:   {tx.Timestamp}");
                    Console.WriteLine();

                    found = true;
                }
            }

            if (!found)
                Console.WriteLine("No transactions found for this wallet.");
        }
    }
}


