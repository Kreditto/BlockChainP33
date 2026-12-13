using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace BlockChainP33.Models
{
    public class Wallet
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public byte[] PublicKey { get; set; }
        private byte[] PrivateKey { get; }
        public Wallet(string name, string address, byte[] publickey, byte[] privateKey)
        {
            Name = name;
            Address = address;
            PublicKey = publickey;
            PrivateKey = privateKey;
        }
        // Метод для підпису даних за допомогою приватного ключа
        public byte[] Sign(byte[] data)
        {
            // Реалізація підпису даних за допомогою приватного ключа
            // Повертає підписані дані у вигляді масиву байтів
            //Тут можна використовувати криптографічні бібліотеки для підпису
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportECPrivateKey(PrivateKey, out _); //Считування приватного ключа
            return ecdsa.SignData(data, HashAlgorithmName.SHA256);
        }
        // Тільки для локального збереження у файл ноди
        public byte[] ExportPrivateKey() => PrivateKey;
    }
}
