using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Npgsql;
using Vorticis.Fiscal.Postgres;

namespace Vorticis.Fiscal.Sefaz;

/// <summary>Parâmetros vigentes de IBS e CBS lidos de <c>core.parametro_legal</c> (ex.: <c>IBS_CBS_NFE</c> e <c>IBS_CBS_NFSE</c>).</summary>
public sealed record ParametrosIbsCbsFiscal(
    string Cst,
    string ClassTrib,
    decimal IbsUfPct,
    decimal IbsMunPct,
    decimal CbsPct,
    bool IncluirNoXml);

/// <summary>Tributos IBS e CBS calculados sobre a base de um item ou serviço (EC 132/2023 e LC 214/2025).</summary>
public sealed record TributosIbsCbsFiscal(
    decimal BaseCalculo,
    decimal IbsUfPct,
    decimal IbsUf,
    decimal IbsMunPct,
    decimal IbsMun,
    decimal CbsPct,
    decimal Cbs,
    string Cst,
    string ClassTrib)
{
    public decimal IbsTotal => IbsUf + IbsMun;
}

public static class CalculadoraIbsCbsFiscal
{
    public const string ChaveNfse = "IBS_CBS_NFSE";
    public const string ChaveNfe = "IBS_CBS_NFE";

    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static string F2(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string F4(decimal v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

    public static TributosIbsCbsFiscal Calcular(decimal baseCalculo, ParametrosIbsCbsFiscal p)
    {
        var bc = Math.Max(0m, R2(baseCalculo));
        var cst = string.IsNullOrWhiteSpace(p.Cst) ? "000" : p.Cst.Trim();
        var cls = string.IsNullOrWhiteSpace(p.ClassTrib) ? "000001" : p.ClassTrib.Trim();
        return new TributosIbsCbsFiscal(bc, p.IbsUfPct, R2(bc * p.IbsUfPct / 100m), p.IbsMunPct, R2(bc * p.IbsMunPct / 100m),
                                        p.CbsPct, R2(bc * p.CbsPct / 100m), cst, cls);
    }

    public static XElement ElementoXml(XNamespace ns, TributosIbsCbsFiscal t)
        => new(ns + "IBSCBS",
            new XElement(ns + "CST", t.Cst.Length > 3 ? t.Cst[..3] : t.Cst),
            new XElement(ns + "cClassTrib", t.ClassTrib.Length > 6 ? t.ClassTrib[..6] : t.ClassTrib),
            new XElement(ns + "gIBSCBS",
                new XElement(ns + "vBC", F2(t.BaseCalculo)),
                new XElement(ns + "gIBSUF", new XElement(ns + "pIBSUF", F4(t.IbsUfPct)), new XElement(ns + "vIBSUF", F2(t.IbsUf))),
                new XElement(ns + "gIBSMun", new XElement(ns + "pIBSMun", F4(t.IbsMunPct)), new XElement(ns + "vIBSMun", F2(t.IbsMun))),
                new XElement(ns + "vIBS", F2(t.IbsTotal)),
                new XElement(ns + "gCBS", new XElement(ns + "pCBS", F4(t.CbsPct)), new XElement(ns + "vCBS", F2(t.Cbs)))));

    public static async Task<ParametrosIbsCbsFiscal?> ConsultarParametroLegalAsync(NpgsqlDataSource ds, string chave, DateOnly data, CancellationToken ct = default)
    {
        await using var cmd = ds.CreateCommand("""
            SELECT valor::text FROM core.parametro_legal
             WHERE chave = @c AND vigencia_inicio <= @d AND (vigencia_fim IS NULL OR vigencia_fim >= @d)
             ORDER BY vigencia_inicio DESC LIMIT 1
            """).Com("c", chave).Com("d", data);
        var json = (string?)await cmd.ExecuteScalarAsync(ct);
        if (json is null) return null;

        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        static string S(JsonElement el, string prop, string padrao)
            => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? padrao) : padrao;
        static decimal D(JsonElement el, string prop)
            => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0m;
        var incluir = !e.TryGetProperty("incluirNoXml", out var inc) || inc.ValueKind != JsonValueKind.False;
        return new ParametrosIbsCbsFiscal(S(e, "cst", "000"), S(e, "cClassTrib", "000001"), D(e, "ibsUfPct"), D(e, "ibsMunPct"), D(e, "cbsPct"), incluir);
    }
}
