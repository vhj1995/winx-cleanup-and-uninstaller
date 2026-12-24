namespace WinXCleanup.Helpers;

public enum StartupAction
{
    None,
    CleanCategories,
    CleanLeftovers
}

public sealed class UacArgs
{
    public StartupAction Action { get; init; } = StartupAction.None;
    public List<string> CategoryIds { get; init; } = [];
    public string? LeftoverPayloadPath { get; init; }
    public bool IsPostUpdate { get; init; }

    public static UacArgs Parse(string[] args)
    {
        if (args.Length == 0)
            return new UacArgs();

        bool isPostUpdate = args.Any(a => a.Equals("--updated", StringComparison.OrdinalIgnoreCase));

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.Equals("--clean", StringComparison.OrdinalIgnoreCase))
            {
                var cleanArgs = ParseCleanCategories(args);
                return new UacArgs
                {
                    Action = cleanArgs.Action,
                    CategoryIds = cleanArgs.CategoryIds,
                    IsPostUpdate = isPostUpdate
                };
            }
            if (arg.Equals("--clean-leftovers", StringComparison.OrdinalIgnoreCase))
            {
                string? payload = null;
                for (int j = 0; j < args.Length - 1; j++)
                {
                    if (args[j].Equals("--payload", StringComparison.OrdinalIgnoreCase))
                    {
                        payload = args[j + 1];
                        break;
                    }
                }
                return new UacArgs
                {
                    Action = StartupAction.CleanLeftovers,
                    LeftoverPayloadPath = payload,
                    IsPostUpdate = isPostUpdate
                };
            }
        }

        return new UacArgs { IsPostUpdate = isPostUpdate };
    }

    private static UacArgs ParseCleanCategories(string[] args)
    {
        var ids = new List<string>();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--categories", StringComparison.OrdinalIgnoreCase))
            {
                ids.AddRange(args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                break;
            }
        }
        return new UacArgs
        {
            Action = StartupAction.CleanCategories,
            CategoryIds = ids
        };
    }

    public static string BuildCleanArgs(IEnumerable<string> categoryIds)
    {
        string joined = string.Join(",", categoryIds);
        return $"--clean --categories \"{joined}\"";
    }

    public static string BuildLeftoverCleanArgs(string payloadPath)
    {
        return $"--clean-leftovers --payload \"{payloadPath}\"";
    }
}
