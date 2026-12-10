using BlockChainP33.Models;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace BlockChainP33.Services
{
    public class WalletService
    {
        public Wallet CreateWallet(string name)
        {
            // Генерація пари ключів (публічного та приватного)
            using var ecdsa = ECDsa.Create();
            var privateKey = ecdsa.ExportECPrivateKey();//Считування приватного ключа
            var publicKey = ecdsa.ExportSubjectPublicKeyInfo(); //Считування публічного ключа
            // Генерація адреси на основі публічного ключа
            var address = GetAddress(publicKey); //Скорочення адреси до 10 символів
            return new Wallet(name, address, publicKey, privateKey);
        }

        private string GetAddress(byte[] publicKey)
        {
            byte[] hash = SHA256.Create().ComputeHash(publicKey);
            return Convert.ToHexString(hash).ToLower()[..10];
        }
        public bool VerifySignature(byte[] data, byte[] signature, byte[] publicKey)
        {
            using var ecdsa = ECDsa.Create(); //Створення нового екземпляру ECDѕа для перевірки підпису
            ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _); //Считування публічного ключа
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256); //Перевірка підпису даних за допомогою публічного ключа
        }
    }

}
