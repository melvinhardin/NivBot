namespace NivBot.DataLayer.Models;

public class DiscordMessage
{
    public int Id { get; set; }
    public required string Message { get; set; }
    public required string Type { get; set; }
}
