using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UnTune.Engine;

/// <summary>What the user chose. Kept as plain "name=value" lines, so a damaged line loses one setting and not all of them.</summary>
public sealed class Settings
{
    // sound
    public int Removal = 100, Strength = 0, Gaps = 70;                  // percent. 0 / 70 = the Balanced preset
    public int Volume = 0, Clarity = 0, LowCut = 0;                     // dB, dB, Hz
    public string Model = "auto";                                       // auto, best, light
    public string Output = "";                                          // device id, empty = the one Windows uses
    public string Skip = "";                                            // programs left alone: exe names separated by |
    // window
    public string Theme = "dark";
    public bool StartWithWindows, StartLive, CloseToTray = true, SeenWelcome;
    public string Learned = "";                                         // safe buffer per device: id=ms separated by |

    [NonSerialized] public bool Original;                               // A/B: hear the original. Not saved

    public static readonly (string Name, int Strength, int Gaps, string About)[] Presets =
    [
        ("Natural", 0, 0, "The model's own result, with nothing added."),
        ("Balanced", 0, 70, "Cleaner pauses, same voice. Best for most videos."),
        ("Strong", 60, 90, "Least music. The voice can sound a little thinner."),
    ];

    public static string Folder => Environment.GetEnvironmentVariable("UNTUNE_DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnTune");
    private static string FilePath => Path.Combine(Folder, "settings.txt");
    private static IEnumerable<FieldInfo> Fields => typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !f.IsNotSerialized);

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                int cut = line.IndexOf('=');
                if (cut < 1) continue;
                FieldInfo? f = Fields.FirstOrDefault(x => x.Name == line.Substring(0, cut));
                string v = line.Substring(cut + 1);
                if (f == null) continue;
                if (f.FieldType == typeof(string)) f.SetValue(s, v);
                else if (f.FieldType == typeof(bool) && bool.TryParse(v, out bool b)) f.SetValue(s, b);
                else if (f.FieldType == typeof(int) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) f.SetValue(s, i);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        s.Removal = Clamp(s.Removal, 0, 100);
        s.Strength = Clamp(s.Strength, 0, 100);
        s.Gaps = Clamp(s.Gaps, 0, 100);
        s.Volume = Clamp(s.Volume, -12, 12);
        s.Clarity = Clamp(s.Clarity, 0, 8);
        s.LowCut = Clamp(s.LowCut, 0, 200);
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".new";
            File.WriteAllLines(temp, Fields.Select(f => f.Name + "=" + Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture)));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public bool Skips(string exe) => Skip.Split('|').Contains(exe, StringComparer.OrdinalIgnoreCase);

    public void SetSkip(string exe, bool skip)
    {
        List<string> all = Skip.Split('|').Where(x => x.Length > 0 && !x.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
        if (skip) all.Add(exe);
        Skip = string.Join("|", all);
    }

    public int LearnedMs(string device) => Learned.Split('|').Select(x => x.Split('=')).Where(x => x.Length == 2 && x[0] == Key(device))
        .Select(x => int.TryParse(x[1], out int ms) ? ms : 0).FirstOrDefault();

    public void Learn(string device, int ms)
    {
        IEnumerable<string> rest = Learned.Split('|').Where(x => x.Length > 0 && !x.StartsWith(Key(device) + "=", StringComparison.Ordinal));
        Learned = string.Join("|", rest.Take(11).Prepend(Key(device) + "=" + ms.ToString(CultureInfo.InvariantCulture)));
    }

    private static string Key(string device) => device.Substring(device.LastIndexOf('.') + 1).Trim('{', '}');
    private static int Clamp(int v, int low, int high) => Math.Max(low, Math.Min(high, v));
}
