using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkSwordsman.AgentBridge
{
    // A request's key=value arguments, as every command (built-in or [UbCommand]) receives them.
    public sealed class UbArgs
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();

        // Every pair in request order, for commands that take free-form keys (set, setmat). A repeated key keeps
        // each pair here; Get returns the last one.
        public IReadOnlyList<KeyValuePair<string, string>> Pairs { get; }

        public UbArgs(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            Pairs = pairs.ToList();
            foreach (var p in Pairs) _values[p.Key] = p.Value;
        }

        public string Get(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;

        // The value, or an ArgumentException naming the missing key.
        public string Require(string key) => Get(key) ?? throw new ArgumentException($"missing argument '{key}'");

        public int Int(string key, int fallback) => int.TryParse(Get(key), out var v) ? v : fallback;

        // 1, true or yes (any case for true) mean true; any other value means false.
        public bool Bool(string key, bool fallback)
        {
            var v = Get(key);
            return v == null ? fallback : v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "yes";
        }
    }
}
