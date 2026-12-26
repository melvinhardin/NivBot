using NetCord;
using NetCord.Rest;
using NivBot.Features.Shared;
using System.Globalization;

namespace NivBot.Features.GoodplaceTask
{
    // Discord texts and components for the task commands, shared by the slash command and component modules.
    internal static class TaskMessages
    {
        // Custom ids: "<id>:<(int)TaskType>". NetCord reads enum parameters by their numeric value.
        public const string SkipId = "task-skip";
        public const string BuySkipId = "task-skip-paid"; // "<id>:<(int)TaskType>:<task key>"
        public const string BlockId = "task-block";
        public const string UnblockId = "task-unblock";

        // Discord allows 25 options in a select menu.
        private const int MaxMenuOptions = 25;

        public static string Render(GoodplaceTaskResult result, TaskType type)
        {
            string kind = type == TaskType.Skill ? "skill" : "boss";
            string command = type == TaskType.Skill ? "/skilltask" : "/bosstask";

            string text = result.Status switch
            {
                GoodplaceTaskStatus.NotRegistered => "You are not registered yet, use /register first.",
                GoodplaceTaskStatus.NoAccounts => "Link an Old School RuneScape account first with /addcharacter.",
                GoodplaceTaskStatus.StatsUnavailable => "TempleOSRS and Wise Old Man can't be reached right now, try again in a few minutes.",
                GoodplaceTaskStatus.NoTasksAvailable => $"There are no other {kind} tasks to assign. Remove blocks with /taskblocks, or ask an admin to check the task settings.",
                GoodplaceTaskStatus.NoActiveTask => $"You don't have a {kind} task, use {command} to get one.",
                GoodplaceTaskStatus.Assigned => NewTask(result.Task),
                GoodplaceTaskStatus.InProgress => Progress(result.Task!),
                GoodplaceTaskStatus.Completed =>
                    $"Task complete: **{result.PreviousTaskName}**! +{result.PointsAwarded} points, +{result.CurrencyAwarded} currency.\n" +
                    (result.Task == null ? $"There are no other {kind} tasks to assign." : NewTask(result.Task)),
                GoodplaceTaskStatus.Skipped => $"Skipped **{result.PreviousTaskName}**{Paid(result)}.\n{NewTask(result.Task)}",
                GoodplaceTaskStatus.SkipOnCooldown => $"Your next free {kind} task skip is in {Duration(result.CooldownRemaining ?? TimeSpan.Zero)}."
                    + (result.Skip is { Cost: > 0 } offer ? $" You can skip now for {Number(offer.Cost)} currency." : ""),
                GoodplaceTaskStatus.NotEnoughCurrency =>
                    $"Skipping costs {Number(result.Skip?.Cost ?? 0)} currency, you have {Number(result.Currency)}. Your next free {kind} task skip is in {Duration(result.CooldownRemaining ?? TimeSpan.Zero)}.",
                GoodplaceTaskStatus.Blocked => $"Blocked **{result.PreviousTaskName}**, undo with /taskblocks.\n{NewTask(result.Task)}",
                GoodplaceTaskStatus.BlockLimitReached => $"You already have the maximum of {result.BlockLimit} blocked {kind} tasks. Remove one with /taskblocks first.",
                _ => "Something went wrong, try again later."
            };

            if (result.OutdatedAccounts is { Count: > 0 } outdated) { return text + OutdatedStats.Notice(outdated); }

            // Stats that aren't behind can still be hours old, so a member who just finished knows what to do
            if (result.Status == GoodplaceTaskStatus.InProgress && result.StatsUpdatedAt is DateTimeOffset at)
            {
                text += $"\n-# Stats from <t:{at.ToUnixTimeSeconds()}:R>. Did more since then? Update your TempleOSRS and check again.";
            }
            return text;
        }

        // Skip and block buttons, shown whenever the user has a task to act on.
        public static IEnumerable<IMessageComponentProperties> Components(GoodplaceTaskResult result, TaskType type)
        {
            bool hasTask = result.Status switch
            {
                GoodplaceTaskStatus.Assigned or
                GoodplaceTaskStatus.InProgress or
                GoodplaceTaskStatus.Skipped or
                GoodplaceTaskStatus.Blocked or
                GoodplaceTaskStatus.SkipOnCooldown or
                GoodplaceTaskStatus.NotEnoughCurrency or
                GoodplaceTaskStatus.BlockLimitReached => true,
                GoodplaceTaskStatus.Completed => result.Task != null,
                _ => false
            };
            if (!hasTask) { return []; }

            return
            [
                new ActionRowProperties
                {
                    SkipButton(result.Skip, type),
                    new ButtonProperties($"{BlockId}:{(int)type}", "Block", ButtonStyle.Danger),
                }
            ];
        }

        // The price is on the button, and only this button can cost currency: an old "Skip (free)" button that is on
        // cooldown by now shows the price first.
        private static ButtonProperties SkipButton(SkipOption? skip, TaskType type) => skip switch
        {
            { Free: false, Cost: > 0 } => new($"{BuySkipId}:{(int)type}:{skip.TaskKey}", $"Skip ({Number(skip.Cost)} currency)", ButtonStyle.Secondary),
            { Free: true } => new($"{SkipId}:{(int)type}", "Skip (free)", ButtonStyle.Secondary),
            _ => new($"{SkipId}:{(int)type}", "Skip", ButtonStyle.Secondary)
        };

        public static string BlocksText(IReadOnlyList<BlockedTask> blocks) => blocks.Count == 0
            ? "You have no blocked tasks."
            : "Your blocked tasks are below, select the ones to unblock.";

        public static IEnumerable<IMessageComponentProperties> BlocksMenu(IReadOnlyList<BlockedTask> blocks)
        {
            if (blocks.Count == 0) { return []; }

            List<BlockedTask> shown = blocks.Take(MaxMenuOptions).ToList();
            return
            [
                new StringMenuProperties(UnblockId, shown.Select(x => new StringMenuSelectOptionProperties(
                    $"{(x.Type == TaskType.Skill ? "Skill" : "Boss")}: {x.Name}",
                    $"{(int)x.Type}:{x.Id}")))
                {
                    Placeholder = "Select tasks to unblock",
                    MinValues = 1,
                    MaxValues = shown.Count
                }
            ];
        }

        // Reads a menu value written by BlocksMenu ("<(int)TaskType>:<id>").
        public static bool TryParseBlockValue(string value, out (TaskType Type, int Id) task)
        {
            task = default;
            string[] parts = value.Split(':');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int type)
                || !Enum.IsDefined(typeof(TaskType), type)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                return false;
            }
            task = ((TaskType)type, id);
            return true;
        }

        private static string NewTask(TaskProgress? task)
        {
            if (task == null) { return "There are no other tasks to assign."; }
            return task.Type == TaskType.Skill
                ? $"Your new skill task: gain **{Number(task.Required)} XP** in **{task.Name}**."
                : $"Your new boss task: get **{Number(task.Required)}** kills of **{task.Name}**.";
        }

        private static string Progress(TaskProgress task)
        {
            long percent = task.Required <= 0 ? 100 : Math.Min(100, task.Gained * 100 / task.Required);
            string unit = task.Type == TaskType.Skill ? "XP" : "kills";
            string kind = task.Type == TaskType.Skill ? "Skill" : "Boss";
            return $"{kind} task: **{task.Name}**, {Number(task.Gained)} / {Number(task.Required)} {unit} ({percent}%).";
        }

        private static string Paid(GoodplaceTaskResult result) => result.CurrencySpent > 0
            ? $" for {Number(result.CurrencySpent)} currency, you have {Number(result.Currency)} left"
            : "";

        private static string Number(long value) => DiscordText.Number(value);

        private static string Duration(TimeSpan time)
        {
            if (time.TotalHours >= 1) { return $"{(int)time.TotalHours}h {time.Minutes}m"; }
            return $"{Math.Max(1, (int)Math.Ceiling(time.TotalMinutes))}m";
        }
    }
}
