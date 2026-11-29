using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RaceHub.Core.Drivers
{
    public sealed class Driver
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string Name { get; set; } = "";
        /// <summary>3-letter broadcast code, e.g. "ALX".</summary>
        public string Code { get; set; } = "";
        /// <summary>CSS hex colour, e.g. "#ff3b30".</summary>
        public string Color { get; set; } = "#ffffff";

        public Driver Clone() => (Driver)MemberwiseClone();
    }

    /// <summary>
    /// The hot-seat roster: everyone who might drive, and who is driving right now.
    /// Not thread-safe; the host serializes access.
    /// </summary>
    public sealed class DriverRoster
    {
        /// <summary>
        /// Eight categorical colours validated for colour-vision deficiency on a dark surface, in a fixed
        /// order (the order is part of the CVD safety). A ninth driver reuses the neutral grey rather
        /// than a generated hue; anyone can pick their own colour.
        /// </summary>
        public static readonly string[] Palette =
        {
            "#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263",
        };

        public const string OverflowColor = "#8e8e93";

        private readonly List<Driver> _drivers = new List<Driver>();

        public IReadOnlyList<Driver> All => _drivers;
        public string? ActiveDriverId { get; private set; }
        public Driver? Active => ActiveDriverId == null ? null : Find(ActiveDriverId);

        public Driver? Find(string id) => _drivers.FirstOrDefault(d => d.Id == id);

        public Driver Add(string name, string? code = null, string? color = null)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) name = "Driver " + (_drivers.Count + 1);
            var driver = new Driver
            {
                Name = name,
                Code = NormalizeCode(code) ?? MakeUniqueCode(name),
                Color = NormalizeColor(color) ?? (_drivers.Count < Palette.Length ? Palette[_drivers.Count] : OverflowColor),
            };
            _drivers.Add(driver);
            return driver;
        }

        public void Load(IEnumerable<Driver> drivers, string? activeId)
        {
            _drivers.Clear();
            _drivers.AddRange(drivers.Select(d => d.Clone()));
            ActiveDriverId = activeId != null && Find(activeId) != null ? activeId : null;
        }

        public bool Update(string id, string? name, string? code, string? color)
        {
            var d = Find(id);
            if (d == null) return false;
            if (!string.IsNullOrWhiteSpace(name)) d.Name = name!.Trim();
            var c = NormalizeCode(code);
            if (c != null) d.Code = c;
            var col = NormalizeColor(color);
            if (col != null) d.Color = col;
            return true;
        }

        public bool Remove(string id)
        {
            var d = Find(id);
            if (d == null) return false;
            _drivers.Remove(d);
            if (ActiveDriverId == id) ActiveDriverId = null;
            return true;
        }

        /// <summary>Sets the active driver. Returns false if unknown or unchanged.</summary>
        public bool SetActive(string? id)
        {
            if (id != null && Find(id) == null) return false;
            if (ActiveDriverId == id) return false;
            ActiveDriverId = id;
            return true;
        }

        /// <summary>The driver after (dir=+1) or before (dir=-1) the active one, wrapping around.</summary>
        public Driver? Neighbour(int dir)
        {
            if (_drivers.Count == 0) return null;
            int idx = ActiveDriverId == null ? -1 : _drivers.FindIndex(d => d.Id == ActiveDriverId);
            if (idx < 0) return dir >= 0 ? _drivers[0] : _drivers[_drivers.Count - 1];
            int n = _drivers.Count;
            return _drivers[((idx + dir) % n + n) % n];
        }

        public static string? NormalizeCode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            var letters = new string(code!.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            if (letters.Length == 0) return null;
            return letters.Length > 3 ? letters.Substring(0, 3) : letters;
        }

        public static string? NormalizeColor(string? color)
        {
            if (string.IsNullOrWhiteSpace(color)) return null;
            var c = color!.Trim();
            if (!c.StartsWith("#")) c = "#" + c;
            if (c.Length != 7 && c.Length != 4) return null;
            for (int i = 1; i < c.Length; i++)
                if (!Uri.IsHexDigit(c[i])) return null;
            return c.ToLowerInvariant();
        }

        /// <summary>Broadcast-style code from a name: first three letters of the last word.</summary>
        public static string MakeCode(string name)
        {
            var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var word = words.Length == 0 ? "DRV" : words[words.Length - 1];
            var sb = new StringBuilder();
            foreach (var ch in word)
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToUpperInvariant(ch));
            var s = sb.ToString();
            if (s.Length >= 3) return s.Substring(0, 3);
            return (s + "XXX").Substring(0, 3);
        }

        private string MakeUniqueCode(string name)
        {
            var baseCode = MakeCode(name);
            if (_drivers.All(d => d.Code != baseCode)) return baseCode;
            for (int i = 2; i < 100; i++)
            {
                var c = baseCode.Substring(0, 2) + (i % 10);
                if (_drivers.All(d => d.Code != c)) return c;
            }
            return baseCode;
        }
    }
}
