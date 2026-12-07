using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace InventarioCompras
{
    public sealed class SalesHistory
    {
        private readonly Dictionary<int, int[]> days = new Dictionary<int, int[]>();
        private string path = "";
        private DateTime lastWrite;
        public string Warning { get; private set; } = "";

        public void Read(string file)
        {
            if (!File.Exists(file))
            {
                days.Clear(); path = file; lastWrite = default;
                Warning = "Aún no hay historial guardado. Puedes usar umbrales en unidades o cajas.";
                return;
            }
            var stamp = File.GetLastWriteTimeUtc(file);
            if (file == path && stamp == lastWrite) return;
            try
            {
                string text;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                var doc = JObject.Parse(text);
                var next = new Dictionary<int, int[]>();
                int incomplete = 0;
                foreach (var prop in doc.Properties())
                {
                    const string suffix = "statproductsSoldList";
                    if (!prop.Name.StartsWith("day", StringComparison.Ordinal) || !prop.Name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                    string number = prop.Name.Substring(3, prop.Name.Length - 3 - suffix.Length);
                    if (!int.TryParse(number, out var savedDay) || savedDay < 2) continue;
                    var values = prop.Value["value"] as JArray;
                    if (values == null) continue;
                    var counts = new int[values.Count];
                    for (int i = 0; i < counts.Length; i++) counts[i] = Math.Max(0, values[i].Value<int>());
                    string revenueText = doc["day" + savedDay + "statbenefits"]?["value"]?.ToString();
                    double.TryParse(revenueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var revenue);
                    // Recorded revenue with zero product counters is ambiguous, not proof of no demand.
                    if (counts.Length == 0 || (counts.All(x => x == 0) && revenue > 0)) { incomplete++; continue; }
                    // GameData advances gameDay before SaveStatistics: "dayN" records sales of day N-1.
                    next[savedDay - 1] = counts;
                }
                days.Clear();
                foreach (var pair in next) days[pair.Key] = pair.Value;
                path = file; lastWrite = stamp;
                Warning = incomplete > 0 ? "Historial incompleto: " + incomplete + " días sin contadores fiables. Se usan días con datos; revisa las fechas en Detalle." : "";
            }
            catch (Exception)
            {
                // A statistics save can be in progress. Never replace a valid reading with partial data.
                if (path != file) days.Clear();
                Warning = "No se pudo leer el historial; se reintentará. Las medias pueden estar pendientes de actualizar.";
            }
        }

        public void Get(int product, int currentDay, int lookback, out double average, out int samples, out int firstDay, out int lastDay)
        {
            long sum = 0; samples = 0; firstDay = 0; lastDay = 0;
            // Empty game arrays are missing records, not zero sales. Use the latest N valid completed days.
            foreach (var day in days.Keys.Where(d => d < currentDay && d >= Math.Max(1, currentDay - 90)).OrderByDescending(d => d))
            {
                var sold = days[day];
                if (product < 0 || product >= sold.Length) continue;
                if (samples == 0) lastDay = day;
                firstDay = day; sum += sold[product]; samples++;
                if (samples >= lookback) break;
            }
            average = samples > 0 ? (double)sum / samples : 0;
        }
    }
}
