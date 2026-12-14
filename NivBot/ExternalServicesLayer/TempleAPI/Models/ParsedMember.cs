namespace NivBot.ExternalServicesLayer.TempleAPI.Models;

public class ParsedMember
{
    public required string OsrsName { get; set; }
    public required ICollection<ParsedItem> Items { get; set; }
}
