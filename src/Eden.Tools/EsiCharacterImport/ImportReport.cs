namespace Eden.Tools.EsiCharacterImport;

public sealed class ImportReport
{
    public long CharacterId { get; set; }
    public string CharacterName { get; set; } = "";
    public long AccountId { get; set; }
    public ImportStatus Status { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
    public TimeSpan Elapsed { get; set; }
    public ImportCounts Counts { get; set; } = new();
    public List<ImportSkipped> Skipped { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public string? Error { get; set; }

    public static ImportReport Failed(long characterId, string name, long accountId, string error, TimeSpan elapsed) =>
        new()
        {
            CharacterId = characterId,
            CharacterName = name,
            AccountId = accountId,
            Status = ImportStatus.Failed,
            Elapsed = elapsed,
            Error = error,
        };

    public void AddSkipped(string type, long id, string reason)
    {
        Skipped.Add(new ImportSkipped(type, id, reason));
    }

    public void AddWarning(string message)
    {
        Warnings.Add(message);
    }
}

public enum ImportStatus
{
    Success,
    Failed,
    Skipped,
}

public sealed record ImportSkipped(string Type, long Id, string Reason);

public sealed class ImportCounts
{
    public int Pilot { get; set; }
    public int CharacterSheet { get; set; }
    public int Wallet { get; set; }
    public int Skills { get; set; }
    public int SkillQueue { get; set; }
    public int Assets { get; set; }
    public int Ships { get; set; }
    public int JumpClones { get; set; }
    public int Implants { get; set; }
    public int LoyaltyBalances { get; set; }
    public int Contacts { get; set; }
    public int BookmarkFolders { get; set; }
    public int Bookmarks { get; set; }
    public int Contracts { get; set; }
    public int IndustryJobs { get; set; }
    public int Mails { get; set; }
    public int MailEntries { get; set; }
    public int Notifications { get; set; }
}
