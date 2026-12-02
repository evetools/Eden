using System.Net;
using System.Text.Json;
using Eden.World.Catalog;
using Eden.World.Storage;

namespace Eden.Tools.EsiCharacterImport;

internal static class Program
{
    private const string WorldOption = "--world";
    private const string AccountIdOption = "--account-id";
    private const string ClientIdOption = "--esi-client-id";
    private const string ClientSecretOption = "--esi-client-secret";
    private const string RefreshTokenOption = "--esi-refresh-token";
    private const string CharacterIdOption = "--esi-character-id";
    private const string TargetPilotIdOption = "--esi-target-pilot-id";
    private const string InteractiveOption = "--esi-interactive";
    private const string DryRunOption = "--dry-run";
    private const string ReportOutputOption = "--esi-report-output";

    private static int Main(string[] args)
    {
        if (!ContainsOption(args, "--esi-import"))
        {
            PrintUsage();
            return 1;
        }

        string? worldPath = Value(args, WorldOption);
        if (worldPath is null)
        {
            Console.Error.WriteLine($"{WorldOption} is required.");
            return 1;
        }

        string? accountIdArg = Value(args, AccountIdOption);
        if (accountIdArg is null || !long.TryParse(accountIdArg, out long accountId))
        {
            Console.Error.WriteLine($"{AccountIdOption} <id> is required (existing account to associate the character with).");
            return 1;
        }

        string? clientId = Value(args, ClientIdOption);
        string? clientSecret = Value(args, ClientSecretOption);
        string? refreshToken = Value(args, RefreshTokenOption);
        string? characterIdArg = Value(args, CharacterIdOption);
        string? targetPilotIdArg = Value(args, TargetPilotIdOption);
        bool interactive = ContainsOption(args, InteractiveOption);
        bool dryRun = ContainsOption(args, DryRunOption);
        string? reportOutput = Value(args, ReportOutputOption);

        long? characterId = characterIdArg is not null && long.TryParse(characterIdArg, out long parsed)
            ? parsed
            : null;

        long? targetPilotId = targetPilotIdArg is not null && long.TryParse(targetPilotIdArg, out long targetParsed)
            ? targetParsed
            : null;

        if (interactive && clientId is null)
        {
            Console.Error.WriteLine($"{ClientIdOption} is required for {InteractiveOption}.");
            return 1;
        }

        if (!interactive && refreshToken is null)
        {
            Console.Error.WriteLine($"{RefreshTokenOption} is required (or use {InteractiveOption}).");
            return 1;
        }

        try
        {
            RunImport(worldPath, accountId, clientId, clientSecret, refreshToken, interactive, characterId, targetPilotId, dryRun, reportOutput);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ESI character import failed: {ex.Message}");
            return 1;
        }
    }

    private static void RunImport(
        string worldPath,
        long accountId,
        string? clientId,
        string? clientSecret,
        string? refreshToken,
        bool interactive,
        long? characterId,
        long? targetPilotId,
        bool dryRun,
        string? reportOutput)
    {
        WorldDatabase database = new(worldPath);
        CatalogProvider catalog = database.Catalog;

        List<ImportReport> reports = [];

        if (interactive)
        {
            if (clientId is null || clientSecret is null)
            {
                throw new InvalidDataException($"{ClientIdOption} and {ClientSecretOption} are required for interactive import.");
            }

            EsiAuth auth = new(clientId, clientSecret);
            string state, codeVerifier;
            string authorizeUrl = auth.GenerateAuthorizationUrl(out state, out codeVerifier);

            Console.WriteLine($"Open this URL in a browser to authorize ESI access:");
            Console.WriteLine(authorizeUrl);
            Console.WriteLine();

            HttpListener listener = auth.StartCallbackListener();
            Console.WriteLine("Waiting for authorization callback on http://127.0.0.1:26004/esi/callback ...");

            string? code = WaitForCallback(listener, auth, TimeSpan.FromMinutes(5));
            listener.Stop();
            if (code is null)
            {
                throw new InvalidDataException("Authorization callback timed out.");
            }

            EsiTokenResponse token = auth.ExchangeCodeAsync(code, codeVerifier).GetAwaiter().GetResult();
            Console.WriteLine("Authorization code exchanged for access token.");
            Console.WriteLine();

            using WorldImporter importer = new(database, catalog, new ImportReport(), dryRun);
            ImportCharacters(importer, accountId, token.AccessToken, characterId, targetPilotId, dryRun, reports);
        }
        else
        {
            EsiAuth auth = new(clientId ?? string.Empty, clientSecret ?? string.Empty);
            EsiTokenResponse token = auth.RefreshAsync(refreshToken!).GetAwaiter().GetResult();
            Console.WriteLine("Access token refreshed.");
            Console.WriteLine();

            using WorldImporter importer = new(database, catalog, new ImportReport(), dryRun);
            ImportCharacters(importer, accountId, token.AccessToken, characterId, targetPilotId, dryRun, reports);
        }

        // Write reports.
        foreach (ImportReport report in reports)
        {
            string line = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Console.WriteLine(line);
            Console.WriteLine();
        }

        if (reportOutput is not null)
        {
            string json = JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(reportOutput, json);
            Console.WriteLine($"Import report written to {reportOutput}.");
        }

        int failed = reports.Count(r => r.Status == ImportStatus.Failed);
        if (failed > 0)
        {
            Console.Error.WriteLine($"{failed} character(s) failed to import.");
        }
        else
        {
            Console.WriteLine($"Import complete: {reports.Count} character(s) processed.");
        }
    }

    private static void ImportCharacters(
        WorldImporter importer,
        long accountId,
        string accessToken,
        long? characterId,
        long? targetPilotId,
        bool dryRun,
        List<ImportReport> reports)
    {
        if (characterId is null)
        {
            throw new InvalidDataException(
                $"Use {CharacterIdOption} <ID> to specify which character to import. " +
                "ESI OAuth tokens are bound to one character; there is no character list endpoint.");
        }

        ImportSingleCharacter(importer, accountId, accessToken, characterId.Value, targetPilotId, dryRun, reports);
    }

    private static void ImportSingleCharacter(
        WorldImporter importer,
        long accountId,
        string accessToken,
        long characterId,
        long? targetPilotId,
        bool dryRun,
        List<ImportReport> reports)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var report = new ImportReport { CharacterId = characterId, CharacterName = characterId.ToString(), AccountId = accountId };

        try
        {
            using EsiClient client = new("EdenEsiCharacterImport/1.0");

            // 1. Character info
            EsiModels.Character? character = client.GetWithETag<EsiModels.Character>($"/characters/{characterId}/").GetAwaiter().GetResult();
            if (character is null)
            {
                report.Status = ImportStatus.Skipped;
                report.Elapsed = sw.Elapsed;
                reports.Add(report);
                return;
            }
            report.CharacterName = character.Name;

            // Determine the Eden pilot ID to use. If a target pilot ID is provided,
            // it remaps the ESI character ID to avoid collisions. Otherwise the ESI
            // character ID is used directly as the Eden pilot ID.
            long pilotId = targetPilotId ?? characterId;

            // 2. Attributes
            EsiModels.CharacterAttributes? attributes = client.GetWithETag<EsiModels.CharacterAttributes>($"/characters/{characterId}/attributes/").GetAwaiter().GetResult()
                ?? new EsiModels.CharacterAttributes(0, 0, 0, 0, 0, 0, 0, null, null);

            // 3. Wallet
            EsiModels.Wallet? wallet = client.GetWithETag<EsiModels.Wallet>($"/characters/{characterId}/wallet/").GetAwaiter().GetResult()
                ?? new EsiModels.Wallet(0);

            // 4. Skills
            List<EsiModels.Skill> skills = client.GetWithETag<List<EsiModels.Skill>>($"/characters/{characterId}/skills/").GetAwaiter().GetResult() ?? [];

            // 5. Skill queue
            List<EsiModels.SkillQueueEntry> skillQueue = client.GetWithETag<List<EsiModels.SkillQueueEntry>>($"/characters/{characterId}/skillqueue/").GetAwaiter().GetResult() ?? [];

            // 6. Assets
            List<EsiModels.Asset> assets = client.GetWithETag<List<EsiModels.Asset>>($"/characters/{characterId}/assets/").GetAwaiter().GetResult() ?? [];

            // 7. Implants (jump clones with implants)
            List<EsiModels.ImplantInfo> implants = client.GetWithETag<List<EsiModels.ImplantInfo>>($"/characters/{characterId}/implants/").GetAwaiter().GetResult() ?? [];

            // 8. Loyalty points
            List<EsiModels.LoyaltyPoint> loyaltyPoints = client.GetWithETag<List<EsiModels.LoyaltyPoint>>($"/characters/{characterId}/loyalty/points/").GetAwaiter().GetResult() ?? [];

            // 9. Contacts
            List<EsiModels.Contact> contacts = client.GetWithETag<List<EsiModels.Contact>>($"/characters/{characterId}/contacts/").GetAwaiter().GetResult() ?? [];

            // 10. Bookmarks
            List<EsiModels.Bookmark> bookmarks = client.GetWithETag<List<EsiModels.Bookmark>>($"/characters/{characterId}/bookmarks/").GetAwaiter().GetResult() ?? [];

            // 11. Contracts
            List<EsiModels.Contract> contracts = client.GetWithETag<List<EsiModels.Contract>>($"/characters/{characterId}/contracts/").GetAwaiter().GetResult() ?? [];

            // 12. Industry jobs
            List<EsiModels.IndustryJob> industryJobs = client.GetWithETag<List<EsiModels.IndustryJob>>($"/characters/{characterId}/industry/jobs/").GetAwaiter().GetResult() ?? [];

            // 13. Mail
            List<EsiModels.MailHeader> mails = client.GetWithETag<List<EsiModels.MailHeader>>($"/characters/{characterId}/mails/").GetAwaiter().GetResult() ?? [];

            // 14. Notifications
            List<EsiModels.Notification> notifications = client.GetWithETag<List<EsiModels.Notification>>($"/characters/{characterId}/notifications/").GetAwaiter().GetResult() ?? [];

            sw.Stop();
            report.Elapsed = sw.Elapsed;

            importer.ImportCharacterAsync(
                accountId: accountId,
                esiCharacterId: characterId,
                pilotId: pilotId,
                character,
                attributes,
                wallet,
                skills,
                skillQueue,
                assets,
                implants,
                loyaltyPoints,
                contacts,
                bookmarks,
                contracts,
                industryJobs,
                mails,
                notifications,
                CancellationToken.None).GetAwaiter().GetResult();

            reports.Add(report);
        }
        catch (Exception ex)
        {
            sw.Stop();
            report.Elapsed = sw.Elapsed;
            report.Status = ImportStatus.Failed;
            report.Error = ex.Message;
            reports.Add(report);
        }
    }

    private static string? WaitForCallback(HttpListener listener, EsiAuth auth, TimeSpan timeout)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.Add(timeout);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (!listener.IsListening)
            {
                return null;
            }

            IAsyncResult result = listener.BeginGetContext(null, null);
            if (result.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(200)))
            {
                HttpListenerContext context = listener.EndGetContext(result);
                string? error = auth.TryGetAuthorizationError(context);
                if (error is not null)
                {
                    SendResponse(context, 400, $"<html><body><h1>ESI Import Cancelled</h1><p>Error: {error}</p></body></html>");
                    return null;
                }

                string? code = auth.TryGetAuthorizationCode(context);
                if (code is not null)
                {
                    SendResponse(context, 200, "<html><body><h1>Authorized</h1><p>You may close this window.</p></body></html>");
                    return code;
                }

                SendResponse(context, 400, "<html><body><h1>Error</h1><p>No authorization code received.</p></body></html>");
            }
        }
        return null;
    }

    private static void SendResponse(HttpListenerContext context, int statusCode, string html)
    {
        byte[] body = System.Text.Encoding.UTF8.GetBytes(html);
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "text/html";
        context.Response.ContentLength64 = body.Length;
        context.Response.OutputStream.Write(body, 0, body.Length);
        context.Response.Close();
    }

    private static bool ContainsOption(string[] args, string option) =>
        Array.IndexOf(args, option) >= 0;

    private static string? Value(string[] args, string option)
    {
        int index = Array.IndexOf(args, option);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Eden ESI Character Import Tool");
        Console.WriteLine();
        Console.WriteLine("Imports an EVE Online character from ESI into an existing Eden world account.");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project src/Eden.Tools/EsiCharacterImport -- --esi-import --world <path> --account-id <id> --esi-character-id <id> [options]");
        Console.WriteLine();
        Console.WriteLine("Required options:");
        Console.WriteLine("  --world <path>               Path to the world.sqlite file.");
        Console.WriteLine("  --account-id <id>            Existing account ID to associate the character with.");
        Console.WriteLine("  --esi-character-id <id>      ESI character ID to import.");
        Console.WriteLine();
        Console.WriteLine("Authentication (choose one):");
        Console.WriteLine("  --esi-interactive            OAuth 2.0 authorization code flow (opens a browser).");
        Console.WriteLine("  --esi-refresh-token <token>  Use a refresh token for non-interactive import.");
        Console.WriteLine();
        Console.WriteLine("Auth client options (required for --esi-interactive):");
        Console.WriteLine("  --esi-client-id <id>         ESI OAuth client ID.");
        Console.WriteLine("  --esi-client-secret <secret> ESI OAuth client secret.");
        Console.WriteLine();
        Console.WriteLine("Optional:");
        Console.WriteLine("  --dry-run                    Validate without writing to the database.");
        Console.WriteLine("  --esi-report-output <path>   Write the import report as JSON to this file.");
        Console.WriteLine("  --esi-target-pilot-id <id>   Collision remapping: use this Eden pilot ID instead of");
        Console.WriteLine("                               the ESI character ID when the ESI ID would collide with");
        Console.WriteLine("                               an existing Eden pilot or the account is full.");
    }
}
