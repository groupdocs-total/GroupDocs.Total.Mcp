using System.Linq;
using GroupDocs.Mcp.Core;
using GroupDocs.Mcp.Core.Licensing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GroupDocs.Total.Mcp;

/// <summary>
/// Licensing for the bundled server: one license file, or one metered key pair, covers every
/// product this server exposes tools for.
/// </summary>
/// <remarks>
/// GroupDocs.Total ships every engine inside a single assembly, and that shapes both halves of
/// this class differently — verified by reflecting over GroupDocs.Total 26.12.0:
///
/// <list type="bullet">
/// <item><b>License file.</b> <c>GroupDocs.Total.License.SetLicense</c> is a static, bundle-wide
/// entry point, so one call licenses everything. Confirmed against a real license: after that one
/// call, engines that expose <c>IsLicensed</c> (Conversion, Assembly, Redaction) all report <c>true</c>.</item>
/// <item><b>Metered.</b> There is deliberately no <c>GroupDocs.Total.Metered</c>. The assembly
/// exposes 14 per-product <c>Metered</c> classes and no bundle-wide one, so the key pair has to be
/// handed to each engine individually.</item>
/// </list>
/// </remarks>
public class TotalLicenseManager : LicenseManager
{
    private readonly ILogger<LicenseManager> _logger;

    /// <summary>
    /// One bundled engine's metered surface: an instance <c>SetMeteredKey</c> and two static
    /// consumption readers, which is the shape every GroupDocs product uses.
    /// </summary>
    /// <remarks>
    /// The readers are wrapped in <see cref="Func{TResult}"/> rather than bound as method groups
    /// because the bundle is not uniform: <c>GroupDocs.Watermark.Metered.GetConsumptionCredit</c>
    /// returns <c>long</c> while every other engine returns <c>decimal</c>, and delegate return
    /// types are invariant over value types.
    /// </remarks>
    private sealed record MeteredEngine(
        string Name,
        Action<string, string> Apply,
        Func<decimal> Quantity,
        Func<decimal> Credit);

    /// <summary>
    /// The engines behind this server's tools. GroupDocs.Total also bundles Assembly, Editor and
    /// Search; no tool here touches them, so metering them would bill nothing and only widen the
    /// failure surface.
    /// </summary>
    private static readonly MeteredEngine[] Engines =
    [
        new("Annotation",
            (pub, prv) => new GroupDocs.Annotation.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Annotation.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Annotation.Metered.GetConsumptionCredit()),
        new("Comparison",
            (pub, prv) => new GroupDocs.Comparison.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Comparison.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Comparison.Metered.GetConsumptionCredit()),
        new("Conversion",
            (pub, prv) => new GroupDocs.Conversion.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Conversion.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Conversion.Metered.GetConsumptionCredit()),
        new("Markdown",
            (pub, prv) => new GroupDocs.Markdown.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Markdown.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Markdown.Metered.GetConsumptionCredit()),
        new("Merger",
            (pub, prv) => new GroupDocs.Merger.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Merger.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Merger.Metered.GetConsumptionCredit()),
        new("Metadata",
            (pub, prv) => new GroupDocs.Metadata.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Metadata.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Metadata.Metered.GetConsumptionCredit()),
        new("Parser",
            (pub, prv) => new GroupDocs.Parser.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Parser.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Parser.Metered.GetConsumptionCredit()),
        new("Redaction",
            (pub, prv) => new GroupDocs.Redaction.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Redaction.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Redaction.Metered.GetConsumptionCredit()),
        new("Signature",
            (pub, prv) => new GroupDocs.Signature.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Signature.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Signature.Metered.GetConsumptionCredit()),
        new("Viewer",
            (pub, prv) => new GroupDocs.Viewer.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Viewer.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Viewer.Metered.GetConsumptionCredit()),
        // Watermark last: its GetConsumptionCredit returns long, so its reading is the only one
        // that loses the fractional part. ReadConsumptionCore walks this array in order and stops
        // at the first engine that answers, so a full-precision engine always wins.
        new("Watermark",
            (pub, prv) => new GroupDocs.Watermark.Metered().SetMeteredKey(pub, prv),
            () => GroupDocs.Watermark.Metered.GetConsumptionQuantity(),
            () => GroupDocs.Watermark.Metered.GetConsumptionCredit()),
    ];

    public TotalLicenseManager(IOptions<McpConfig> config, ILogger<LicenseManager> logger)
        : base(config, logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Every bundled engine lives in GroupDocs.Total.dll, so the engine reported by
    /// <c>get_license_status</c> is that one assembly rather than an arbitrarily chosen product.
    /// </summary>
    protected override Type? EngineMarkerType => typeof(global::GroupDocs.Total.License);

    /// <summary>
    /// One static call licenses the whole bundle. It throws <c>FileNotFoundException</c> on a bad
    /// path, which Core turns into a diagnostic rather than a silent fall-through to evaluation.
    /// </summary>
    protected override void SetLicenseFromPath(string licensePath)
        => global::GroupDocs.Total.License.SetLicense(licensePath);

    /// <summary>
    /// Hands the key pair to each bundled engine, stopping at the first rejection.
    /// </summary>
    /// <remarks>
    /// The first engine is treated as the bundle's verdict. Every engine lives in the one
    /// GroupDocs.Total assembly over a single licensing subsystem, so a pair the first one
    /// rejects will be rejected by all eleven - and each rejection costs a failed round trip to
    /// the GroupDocs servers. Trying them all turned a mistyped key into a 15-second stall on the
    /// first tool call; failing fast makes it about one and a half.
    ///
    /// Stopping early also errs in the safe direction: the server reports evaluation, which is
    /// what it is, rather than "metered" over a bundle that is only partly licensed.
    /// </remarks>
    protected override void SetMeteredKeyCore(string publicKey, string privateKey)
    {
        var first = Engines[0];
        try
        {
            first.Apply(publicKey, privateKey);
        }
        catch (Exception ex)
        {
            // Let Core record the reason. Without this the status would read "no license
            // configured", which is false and sends the customer looking in the wrong place.
            throw new InvalidOperationException(
                $"The bundled engines rejected the metered key pair ({first.Name}: " +
                $"{ex.GetType().Name}: {ex.Message}).", ex);
        }

        // The pair is good, so the rest are local bookkeeping. Still guarded: one engine failing
        // here would leave it in evaluation while the server reports metered mode, which is worth
        // shouting about rather than swallowing.
        var failures = new List<string>();
        foreach (var engine in Engines.Skip(1))
        {
            try
            {
                engine.Apply(publicKey, privateKey);
            }
            catch (Exception ex)
            {
                failures.Add($"{engine.Name} ({ex.GetType().Name}: {ex.Message})");
            }
        }

        if (failures.Count > 0)
        {
            _logger.LogError(
                "Metered key applied to {Applied} of {Total} bundled engines. These are still " +
                "unlicensed and their output may carry evaluation limitations: {Failures}",
                Engines.Length - failures.Count, Engines.Length, string.Join("; ", failures));
        }
    }

    /// <summary>
    /// Reads metered usage from the first engine that answers.
    /// </summary>
    /// <remarks>
    /// Deliberately not a sum. Metered usage is billed against the GroupDocs account, not per
    /// product: with the key applied to all eleven engines, every one of them reports the same
    /// account-wide quantity and credit (measured — identical to the last decimal place). Adding
    /// them would report eleven times the real figure, which is exactly the plausible-looking
    /// wrong number this release exists to eliminate.
    /// </remarks>
    protected override MeteredConsumption ReadConsumptionCore()
    {
        Exception? firstFailure = null;

        foreach (var engine in Engines)
        {
            try
            {
                return new MeteredConsumption
                {
                    Quantity = engine.Quantity(),
                    Credit = engine.Credit()
                };
            }
            catch (Exception ex)
            {
                firstFailure ??= ex;
                _logger.LogDebug(ex, "Could not read metered consumption from {Engine}.", engine.Name);
            }
        }

        // Let Core's handler record the reason; it never fabricates a zero.
        throw firstFailure ?? new InvalidOperationException(
            "No bundled engine could report metered consumption.");
    }
}
