using BrimDeck.Core;

namespace BrimDeck;

// Index only the options offered by this selector, including their language-independent keys.
internal sealed class SourceSearch(IEnumerable<ProviderId> sources, Func<ProviderId, string> label)
{
    private readonly (ProviderId Id, string[] Terms)[] _options = sources.Select(id =>
        (id, Aliases(id).Prepend(label(id)).Append(ProviderCatalog.Key(id)).Select(Normalize).Distinct().ToArray())).ToArray();

    private static string[] Aliases(ProviderId id) => id switch
    {
        ProviderId.Codex => ["ChatGPT", "GPT", "OpenAI"],
        ProviderId.Antigravity => ["Gemini", "Google", "谷歌"],
        ProviderId.Claude => ["Claude Code", "Anthropic"],
        ProviderId.Copilot => ["Copilot CLI"],
        ProviderId.GlmChina => ["智谱", "Zhipu"],
        ProviderId.ZCode => ["智谱", "Zhipu", "Z.ai", "GLM"],
        ProviderId.Kimi or ProviderId.KimiApi or ProviderId.KimiPlatform => ["Moonshot", "月之暗面"],
        ProviderId.MiMo or ProviderId.MiMoApi or ProviderId.MiMoLinked or ProviderId.MiMoTokenPlan => ["小米"],
        ProviderId.Qianwen or ProviderId.QwenWorkCn or ProviderId.QwenWork or ProviderId.QwenCloud => ["千问", "Qwen", "Qianwen"],
        ProviderId.Doubao => ["豆包"],
        ProviderId.Muse => ["Meta", "Meta AI"],
        ProviderId.VolcengineArk => ["火山方舟"],
        ProviderId.Custom => ["自定义"],
        _ => []
    };

    private static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public IEnumerable<ProviderId> Find(string text)
    {
        string query = Normalize(text);
        if (query.Length == 0) return [];
        // Score each option once by its best name or alias. OrderBy keeps catalog order for ties.
        return _options.Select(option => (option.Id, Rank: option.Terms.Min(Rank)))
            .Where(match => match.Rank != int.MaxValue).OrderBy(match => match.Rank).Select(match => match.Id);

        int Rank(string term)
        {
            if (term == query) return 0;
            if (term.StartsWith(query, StringComparison.Ordinal)) return 1;
            if (term.Contains(query, StringComparison.Ordinal)) return 2;
            // Skipped letters still count, e.g. the G, p and t in GitHub Copilot.
            int next = 0;
            foreach (char c in term)
                if (c == query[next] && ++next == query.Length) return 3;
            return int.MaxValue;
        }
    }
}
