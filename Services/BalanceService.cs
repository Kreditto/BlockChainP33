using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace BlockChainP33.Services
{
     public class BalanceService
     {
        //Метод для отримання балансу певної адреси на основі списку блоків у блокчейні
        public decimal GetBalance(string address, List<Block> chain)
        {
            decimal balance = 0; //Ініціалізуємо баланс на е
            foreach (var block in chain)
            {
                foreach (var transaction in block.Transactions)
                {
                    if (transaction.From == address)
                    {
                        balance -= transaction.Amount; //Якщо адреса є відправником, зменшуємо баланс на суму транзакції
                    }
                    if (transaction.To == address)
                    {
                        balance += transaction.Amount; //Якщо адреса с отримувачем, збільшуємо баланс на суму транзакції
                    }

                }
            }
            return balance;
        }

        //Метод для перевірки, чи має певна адреса достатньо балансу для здійснення транзакції  
        public bool HasSufficientBalance(string address, decimal amount, List<Block> chain) //todo Додати перевірку мемпулу транзакцій
        {
            var balance = GetBalance(address, chain);
            return balance >= amount; //Перевіряємо, чи достатньо балансу для здійснення транзакції
        }
     }
}
