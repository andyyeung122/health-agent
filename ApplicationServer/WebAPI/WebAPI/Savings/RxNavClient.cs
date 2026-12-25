using System.Globalization;
using System.Text.RegularExpressions;

namespace WebAPI.Savings;

public interface IRxNavClient
{
    // Both throw SavingsSourceException when RxNav gives no usable answer; no match is an empty result.
    Task<MedicineMatch> FindGenericsAsync(string name, CancellationToken ct);
    Task<IReadOnlyList<string>> GetProductCodesAsync(string rxcui, CancellationToken ct);
}

public record GenericMedicine(string Rxcui, string Name);

// Every generic product the name could mean, and the brand it was matched through, if any.
public record MedicineMatch(string? Brand, IReadOnlyList<GenericMedicine> Generics, SavingsSource Source);

// Medicine names from the National Library of Medicine. Its HttpClient writes no logs (see Program.cs).
public partial class RxNavClient(HttpClient http) : IRxNavClient
{
    public const string BaseUrl = "https://rxnav.nlm.nih.gov/REST/";
    private const string Site = "rxnav.nlm.nih.gov";

    // RxNav always offers something: "crutches" scores 0.4 and "asprin 81 mg" 5.9, for acetaminophen.
    // Of about 50 names tried, real matches scored 8.5 or more.
    private const decimal WeakestMatch = 8;

    public Task<MedicineMatch> FindGenericsAsync(string name, CancellationToken ct) =>
        SavingsSourceException.Guard(Site, async () =>
        {
            var version = SavingsJson.Get<RxNormVersion>(http, "version.json", ct);
            var found = await SavingsJson.Get<Approximate>(http, $"approximateTerm.json?term={Uri.EscapeDataString(name)}&maxEntries=20&option=1", ct);
            var best = (found.ApproximateGroup.Candidate ?? [])
                .Where(c => c.Rank == "1" && decimal.Parse(c.Score, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) >= WeakestMatch)
                .Select(c => c.Rxcui).Distinct().Take(5);
            var concepts = await Task.WhenAll(best.Select(id => Concept(id, ct)));

            var generics = concepts.SelectMany(c => c.Generics).DistinctBy(g => g.Rxcui).Where(g => HasStrengths(g.Name, name)).ToList();
            // "atorvastatin 20 mg" also returns every pill that combines it with something else.
            if (generics.Any(g => !IsCombination(g)))
                generics.RemoveAll(IsCombination);
            var brands = concepts.SelectMany(c => c.Brands).Distinct().ToList();
            return new MedicineMatch(
                brands.Count == 1 && generics.Count > 0 ? brands[0] : null,
                generics.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                new SavingsSource("RxNorm, National Library of Medicine", "https://www.nlm.nih.gov/research/umls/rxnorm/",
                    DateOnly.ParseExact((await version).Version, "dd-MMM-yyyy", CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }, ct);

    public Task<IReadOnlyList<string>> GetProductCodesAsync(string rxcui, CancellationToken ct) =>
        SavingsSourceException.Guard<IReadOnlyList<string>>(Site, async () =>
            (await SavingsJson.Get<Ndcs>(http, $"rxcui/{Uri.EscapeDataString(rxcui)}/ndcs.json", ct)).NdcGroup.NdcList?.Ndc ?? [], ct);

    private async Task<(List<GenericMedicine> Generics, List<string> Brands)> Concept(string rxcui, CancellationToken ct)
    {
        var id = Uri.EscapeDataString(rxcui);
        var about = SavingsJson.Get<About>(http, $"rxcui/{id}/properties.json", ct);
        var groups = (await SavingsJson.Get<Related>(http, $"rxcui/{id}/related.json?tty=SCD+BN", ct)).RelatedGroup.ConceptGroup ?? [];
        List<GenericMedicine> Of(string tty) =>
            groups.Where(g => g.Tty == tty).SelectMany(g => g.ConceptProperties ?? []).Select(p => new GenericMedicine(p.Rxcui, p.Name)).ToList();

        // Brand types are BN, BPCK and SBD…; a generic is related to every brand of it, which says nothing about this search.
        var type = (await about).Properties?.Tty ?? "";
        return (Of("SCD"), type.StartsWith('B') || type.StartsWith("SB", StringComparison.Ordinal) ? Of("BN").Select(b => b.Name).ToList() : []);
    }

    private static bool IsCombination(GenericMedicine medicine) => medicine.Name.Contains(" / ");

    // RxNav matches "advil 300 mg" to Advil 200 mg. A strength the user typed must be in the product's name, which uses MG.
    private static bool HasStrengths(string product, string typed) =>
        Strength().Matches(ThousandsComma().Replace(typed, "")).All(m =>
        {
            var amount = decimal.Parse(m.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)
                * m.Groups[2].Value.ToLowerInvariant() switch { "g" => 1000m, "mcg" => 0.001m, _ => 1m };
            return Regex.IsMatch(product, $@"(?<![0-9.]){Regex.Escape(amount.ToString("0.######", CultureInfo.InvariantCulture))} MG\b");
        });

    // Not "160 mg/5 ml" or "160 mg per 5 ml": RxNorm gives liquids per single ml.
    [GeneratedRegex(@"(?<![0-9.])([0-9]{1,6}(?:\.[0-9]{1,6})?)\s*(mg|mcg|g)\b(?!\s*(?:/|per\b))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Strength();

    [GeneratedRegex("(?<=[0-9]),(?=[0-9]{3})")]
    private static partial Regex ThousandsComma();

    private record RxNormVersion(string Version);
    private record Approximate(ApproximateGroup ApproximateGroup);
    private record ApproximateGroup(List<Candidate>? Candidate = null);
    private record Candidate(string Rxcui, string Score, string Rank);
    private record About(AboutProperties? Properties = null);
    private record AboutProperties(string Tty);
    private record Related(RelatedGroup RelatedGroup);
    private record RelatedGroup(List<ConceptGroup>? ConceptGroup = null);
    private record ConceptGroup(string Tty, List<ConceptProperties>? ConceptProperties = null);
    private record ConceptProperties(string Rxcui, string Name);
    private record Ndcs(NdcGroup NdcGroup);
    private record NdcGroup(NdcList? NdcList = null);
    private record NdcList(List<string>? Ndc = null);
}
