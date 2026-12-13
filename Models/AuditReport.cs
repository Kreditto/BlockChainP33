namespace BlockChainP33.Models
{
    // Одна знайдена проблема: у якому блоці і що саме не так
    public class AuditIssue
    {
        public int BlockIndex { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    // Результат повного аудиту блокчейну
    public class AuditReport
    {
        public List<AuditIssue> Issues { get; } = new();
        public int BlockCount { get; set; }
        public int TransactionCount { get; set; }      // усі транзакції, разом з coinbase
        public int CoinbaseCount { get; set; }
        public decimal TotalTransferred { get; set; }  // сума звичайних переказів (без coinbase)
        public string? TopUserAddress { get; set; }
        public int TopUserOperations { get; set; }
        public bool IsValid => Issues.Count == 0;
    }
}