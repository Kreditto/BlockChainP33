namespace BlockChainP33.Models
{
    // Інформація про сусідню ноду та результат останньої перевірки (PING/PONG)
    public class PeerInfo
    {
        public const string Unknown = "UNKNOWN";
        public const string Online = "ONLINE";
        public const string Offline = "OFFLINE";

        public string Ip { get; set; } = string.Empty;
        public int Port { get; set; }
        public string Status { get; set; } = Unknown;
        // Час між надсиланням PING і отриманням PONG
        public double? LatencyMs { get; set; }
        public DateTime? LastChecked { get; set; }
    }
}