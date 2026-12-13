using BlockChainP33.Models;
using System.Security.Cryptography;

namespace BlockChainP33.Services
{
    public class WalletService
    {
        public Wallet CreateWallet(string name)
        {
            using var ecdsa = ECDsa.Create();
            var privateKey = ecdsa.ExportECPrivateKey();
            var publicKey = ecdsa.ExportSubjectPublicKeyInfo();
            var address = GetAddress(publicKey);
            return new Wallet(name, address, publicKey, privateKey);
        }

        // Адреса = перші 40 hex-символів SHA-256 від публічного ключа
        public string GetAddress(byte[] publicKey)
        {
            byte[] hash = SHA256.HashData(publicKey);
            return Convert.ToHexString(hash).ToLower()[..40];
        }

        public static bool IsValidAddress(string address)
        {
            if (string.IsNullOrEmpty(address) || address.Length != 40)
                return false;
            foreach (char c in address)
            {
                if (!Uri.IsHexDigit(c))
                    return false;
            }
            return true;
        }

        public bool VerifySignature(byte[] data, byte[] signature, byte[] publicKey)
        {
            try
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _);
                return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256);
            }
            catch (CryptographicException)
            {
                // Пошкоджений ключ або підпис - вважаємо підпис недійсним
                return false;
            }
        }
    }
}