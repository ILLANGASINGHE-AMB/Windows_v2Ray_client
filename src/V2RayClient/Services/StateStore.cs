using System.Text.Json;
using V2RayClient.Models;

namespace V2RayClient.Services;

public sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    public AppStateData Data { get; private set; } = new();

    public void Load()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(AppPaths.StateFile))
                {
                    var raw = File.ReadAllText(AppPaths.StateFile);
                    var loaded = JsonSerializer.Deserialize<AppStateData>(raw, JsonOpts);
                    if (loaded != null)
                    {
                        Data = loaded;
                    }
                }
            }
            catch
            {
                Data = new AppStateData();
            }

            EnsureDefaults();
            SaveInternal();
        }
    }

    public void Save()
    {
        lock (_sync)
        {
            EnsureDefaults();
            SaveInternal();
        }
    }

    public void ResetAll()
    {
        lock (_sync)
        {
            Data = new AppStateData();
            EnsureDefaults();
            SaveInternal();
        }
    }

    private void EnsureDefaults()
    {
        Data.Settings ??= new AppSettings();
        if (string.IsNullOrWhiteSpace(Data.Settings.DeviceId))
        {
            Data.Settings.DeviceId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        }

        Data.Groups ??= [];
        if (!Data.Groups.Any(g => g.Id == "local"))
        {
            Data.Groups.Insert(0, new SubscriptionGroup
            {
                Id = "local",
                Name = "Local",
                Url = ""
            });
        }

        Data.Nodes ??= [];
        foreach (var node in Data.Nodes.Where(n => !n.GeoVerified))
        {
            // Drop unverified guesses from older versions; the real flag is detected on connect.
            node.CountryFlag = ShareLinkCodec.InferCountryFlag(node.Remarks);
        }
        if (!string.IsNullOrWhiteSpace(Data.Settings.SelectedNodeId) &&
            Data.Nodes.All(n => n.Id != Data.Settings.SelectedNodeId))
        {
            Data.Settings.SelectedNodeId = Data.Nodes.FirstOrDefault()?.Id;
        }
        else if (string.IsNullOrWhiteSpace(Data.Settings.SelectedNodeId) && Data.Nodes.Count > 0)
        {
            Data.Settings.SelectedNodeId = Data.Nodes[0].Id;
        }
    }

    private void SaveInternal()
    {
        try
        {
            var json = JsonSerializer.Serialize(Data, JsonOpts);
            var tmp = AppPaths.StateFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.StateFile, overwrite: true);
        }
        catch
        {
            // Ignore transient IO issues
        }
    }
}
