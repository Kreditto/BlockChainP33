using System.Text.Json;

namespace BlockChainP33.Models
{
    // Універсальне мережеве повідомлення: тип + довільні дані у форматі JSON
    public class NetworkMessage
    {
        public string Type { get; set; } = string.Empty;
        public JsonElement Data { get; set; }
    }
}