namespace NivBot.DataLayer.Models;

// A boss, clue or minigame from the hiscores, synced with /syncactivities.
public class Activity
{
    public int Id { get; set; }
    public required int OsrsId { get; set; }
    public required string OsrsName { get; set; }

    // Bonus points (and currency) for completing a boss task of this activity, set with /setbosspoints.
    public int Points { get; set; }
}
