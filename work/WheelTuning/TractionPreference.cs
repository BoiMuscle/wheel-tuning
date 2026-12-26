using System.Globalization;
using System.IO;
using System.Text;

namespace WheelTuning;

internal sealed class TractionPreference
{
    private readonly string path;
    private int saved = 100;

    internal TractionPreference(string folder) => path = Path.Combine(folder, "traction-percent.txt");

    internal int Load()
    {
        saved = 100;
        if (File.Exists(path) && new FileInfo(path).Length <= 16 &&
            int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
            value is >= 100 and <= 200) saved = value;
        return saved;
    }

    internal void Save(int percent)
    {
        if (percent is < 100 or > 200) throw new System.ArgumentOutOfRangeException(nameof(percent));
        if (percent == saved) return;
        WheelFiles.AtomicWrite(path, Encoding.ASCII.GetBytes(percent.ToString(CultureInfo.InvariantCulture)), true);
        saved = percent;
    }
}
