using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vorticis.Fiscal.Bancario;

/// <summary>Dados de um título para geração de remessa CNAB 240/400.</summary>
public sealed record TituloCnab(
    string NossoNumero,
    string NumeroDocumento,
    DateOnly Vencimento,
    decimal Valor,
    string PagadorDocumento,
    string PagadorNome,
    DateOnly Emissao);

/// <summary>Título liquidado ou baixado lido de um arquivo de retorno CNAB 240/400.</summary>
public sealed record RetornoCnabItem(string NossoNumero, DateOnly? DataPagamento, decimal ValorPago, string CodigoOcorrencia);

/// <summary>Lançamento bancário lido de extrato OFX ou CSV.</summary>
public sealed record MovimentoExtratoImportado(string FitId, DateOnly Data, string Historico, decimal Valor, char Tipo);

/// <summary>
/// Gerador de remessa e leitor de retorno CNAB 240/400 (padrão FEBRABAN), gerador de Pix Cobrança (EMV BR Code com CRC16-CCITT)
/// e leitor de extratos bancários OFX (SGML/XML) e CSV para conciliação financeira.
/// </summary>
public static partial class IntegracaoBancaria
{
    private static string Dig(string? s) => new((s ?? "").Where(char.IsAsciiDigit).ToArray());

    private static string PadNum(string? s, int tam)
    {
        var d = Dig(s);
        return d.Length >= tam ? d[^tam..] : d.PadLeft(tam, '0');
    }

    private static string PadTxt(string? s, int tam)
    {
        var t = SemAcento((s ?? "").Trim()).ToUpperInvariant();
        return t.Length >= tam ? t[..tam] : t.PadRight(tam, ' ');
    }

    private static string SemAcento(string texto)
    {
        var norm = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && ch is >= ' ' and <= '~')
                sb.Append(ch);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ Pix Cobrança (BR Code EMV + CRC16-CCITT)

    /// <summary>Monta o payload "Pix Copia e Cola" (EMV QRCPS-MPM, padrão Banco Central do Brasil) com CRC16-CCITT.</summary>
    public static string GerarPixBrCode(
        string chavePix, string nomeRecebedor, string cidadeRecebedor, decimal? valor = null, string? txId = null, string? descricao = null)
    {
        if (string.IsNullOrWhiteSpace(chavePix)) throw new ArgumentException("Informe a chave Pix.");
        static string Tlv(string id, string v) => $"{id}{v.Length:00}{v}";

        var mai = Tlv("00", "br.gov.bcb.pix") + Tlv("01", chavePix.Trim())
                + (string.IsNullOrWhiteSpace(descricao) ? "" : Tlv("02", SemAcento(descricao.Trim())[..Math.Min(descricao.Trim().Length, 40)]));

        var nome = SemAcento(string.IsNullOrWhiteSpace(nomeRecebedor) ? "BENEFICIARIO" : nomeRecebedor.Trim());
        if (nome.Length > 25) nome = nome[..25];
        var cid = SemAcento(string.IsNullOrWhiteSpace(cidadeRecebedor) ? "SAO PAULO" : cidadeRecebedor.Trim());
        if (cid.Length > 15) cid = cid[..15];
        var tx = Regex.Replace(SemAcento(txId ?? "***"), "[^A-Za-z0-9*]", "");
        if (tx.Length == 0) tx = "***";
        if (tx.Length > 25) tx = tx[..25];

        var sb = new StringBuilder();
        sb.Append(Tlv("00", "01"));                               // Payload Format Indicator
        sb.Append(Tlv("26", mai));                                // Merchant Account Information (Pix)
        sb.Append(Tlv("52", "0000"));                             // Merchant Category Code
        sb.Append(Tlv("53", "986"));                              // Moeda BRL (ISO 4217)
        if (valor is > 0)
            sb.Append(Tlv("54", valor.Value.ToString("0.00", CultureInfo.InvariantCulture)));
        sb.Append(Tlv("58", "BR"));
        sb.Append(Tlv("59", nome));
        sb.Append(Tlv("60", cid));
        sb.Append(Tlv("62", Tlv("05", tx)));
        sb.Append("6304");                                        // Tag CRC16
        sb.Append(CalcularCrc16Ccitt(sb.ToString()));
        return sb.ToString();
    }

    public static string CalcularCrc16Ccitt(string payload)
    {
        ushort crc = 0xFFFF;
        foreach (var b in Encoding.UTF8.GetBytes(payload))
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    public static bool ValidarPixBrCode(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length < 12) return false;
        var corpo = payload[..^4];
        var crc = payload[^4..];
        return string.Equals(CalcularCrc16Ccitt(corpo), crc, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ CNAB 400 e CNAB 240 (remessa + retorno)

    /// <summary>Gera arquivo de remessa CNAB 400 (linhas de exatamente 400 caracteres, padrão FEBRABAN).</summary>
    public static string GerarRemessaCnab400(
        string codigoBanco, string agencia, string conta, string cnpjEmpresa, string razaoEmpresa, int numeroRemessa,
        IReadOnlyList<TituloCnab> titulos, DateOnly? dataGeracao = null)
    {
        if (titulos.Count == 0) throw new ArgumentException("Inclua pelo menos um título na remessa CNAB.");
        var hoje = dataGeracao ?? DateOnly.FromDateTime(DateTime.Today);
        var linhas = new List<string>(titulos.Count + 2);
        var seq = 1;

        // Header (400 chars)
        var header = "0" + "1" + PadTxt("REMESSA", 7) + "01" + PadTxt("COBRANCA", 15)
                   + PadNum(agencia, 4) + "00" + PadNum(conta, 6) + new string(' ', 8)
                   + PadTxt(razaoEmpresa, 30) + PadNum(codigoBanco, 3) + PadTxt("BANCO", 15)
                   + hoje.ToString("ddMMyy", CultureInfo.InvariantCulture) + new string(' ', 294)
                   + seq.ToString("D6", CultureInfo.InvariantCulture);
        linhas.Add(AjustarTamanho(header, 400));

        foreach (var t in titulos)
        {
            seq++;
            var docPag = Dig(t.PagadorDocumento);
            var tipoInscPag = docPag.Length == 11 ? "01" : "02";
            var centavos = (long)Math.Round(t.Valor * 100m, MidpointRounding.AwayFromZero);
            var det = "1" + "02" + PadNum(cnpjEmpresa, 14) + PadNum(agencia, 4) + "00" + PadNum(conta, 6) + new string(' ', 11)
                    + PadTxt(t.NumeroDocumento, 25) + PadNum(t.NossoNumero, 10) + new string(' ', 35)
                    + "01" + PadTxt(t.NumeroDocumento, 10) + t.Vencimento.ToString("ddMMyy", CultureInfo.InvariantCulture)
                    + centavos.ToString("D13", CultureInfo.InvariantCulture) + PadNum(codigoBanco, 3) + "00000" + "01" + "N"
                    + t.Emissao.ToString("ddMMyy", CultureInfo.InvariantCulture) + new string(' ', 62)
                    + tipoInscPag + PadNum(docPag, 14) + PadTxt(t.PagadorNome, 40) + new string(' ', 126)
                    + seq.ToString("D6", CultureInfo.InvariantCulture);
            linhas.Add(AjustarTamanho(det, 400));
        }

        seq++;
        var trailer = "9" + new string(' ', 393) + seq.ToString("D6", CultureInfo.InvariantCulture);
        linhas.Add(AjustarTamanho(trailer, 400));
        return string.Join("\r\n", linhas) + "\r\n";
    }

    /// <summary>Gera arquivo de remessa CNAB 240 (linhas de exatamente 240 caracteres: header arquivo/lote, segmentos P+Q, trailers).</summary>
    public static string GerarRemessaCnab240(
        string codigoBanco, string agencia, string conta, string cnpjEmpresa, string razaoEmpresa, int numeroRemessa,
        IReadOnlyList<TituloCnab> titulos, DateOnly? dataGeracao = null)
    {
        if (titulos.Count == 0) throw new ArgumentException("Inclua pelo menos um título na remessa CNAB.");
        var hoje = dataGeracao ?? DateOnly.FromDateTime(DateTime.Today);
        var bco = PadNum(codigoBanco, 3);
        var linhas = new List<string>();

        linhas.Add(AjustarTamanho(
            bco + "00000" + new string(' ', 9) + "2" + PadNum(cnpjEmpresa, 14) + new string(' ', 20)
            + PadNum(agencia, 5) + " " + PadNum(conta, 12) + " " + " " + PadTxt(razaoEmpresa, 30)
            + PadTxt("BANCO", 30) + new string(' ', 10) + "1" + hoje.ToString("ddMMyyyy", CultureInfo.InvariantCulture)
            + "120000" + numeroRemessa.ToString("D6", CultureInfo.InvariantCulture) + "08900000", 240));

        linhas.Add(AjustarTamanho(
            bco + "00011R01  045 " + "2" + PadNum(cnpjEmpresa, 15) + new string(' ', 20)
            + PadNum(agencia, 5) + " " + PadNum(conta, 12) + "   " + PadTxt(razaoEmpresa, 30)
            + new string(' ', 80) + numeroRemessa.ToString("D8", CultureInfo.InvariantCulture)
            + hoje.ToString("ddMMyyyy", CultureInfo.InvariantCulture), 240));

        var seqLote = 0;
        foreach (var t in titulos)
        {
            seqLote++;
            var centavos = (long)Math.Round(t.Valor * 100m, MidpointRounding.AwayFromZero);
            linhas.Add(AjustarTamanho(
                bco + "00013" + seqLote.ToString("D5", CultureInfo.InvariantCulture) + "P 01"
                + PadNum(agencia, 5) + " " + PadNum(conta, 12) + "  " + PadNum(t.NossoNumero, 20)
                + "11122" + PadTxt(t.NumeroDocumento, 15) + t.Vencimento.ToString("ddMMyyyy", CultureInfo.InvariantCulture)
                + centavos.ToString("D15", CultureInfo.InvariantCulture) + "00000 02N"
                + t.Emissao.ToString("ddMMyyyy", CultureInfo.InvariantCulture), 240));

            seqLote++;
            var docPag = Dig(t.PagadorDocumento);
            linhas.Add(AjustarTamanho(
                bco + "00013" + seqLote.ToString("D5", CultureInfo.InvariantCulture) + "Q 01"
                + (docPag.Length == 11 ? "1" : "2") + PadNum(docPag, 15) + PadTxt(t.PagadorNome, 40), 240));
        }

        linhas.Add(AjustarTamanho(bco + "00015" + new string(' ', 9) + (seqLote + 2).ToString("D6", CultureInfo.InvariantCulture), 240));
        linhas.Add(AjustarTamanho(bco + "99999" + new string(' ', 9) + "000001" + (linhas.Count + 1).ToString("D6", CultureInfo.InvariantCulture), 240));
        return string.Join("\r\n", linhas) + "\r\n";
    }

    /// <summary>Lê títulos de um arquivo de retorno CNAB 400 (registro tipo 1) ou CNAB 240 (segmentos T+U).</summary>
    public static IReadOnlyList<RetornoCnabItem> LerRetornoCnab(string conteudo)
    {
        var itens = new List<RetornoCnabItem>();
        var linhas = conteudo.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (linhas.Length == 0) return itens;

        var cnab240 = linhas[0].Length is >= 235 and <= 245;
        if (cnab240)
        {
            string? ultimoNosso = null;
            string ultimaOcorrencia = "06";
            foreach (var l in linhas)
            {
                if (l.Length < 14 || l[7] != '3') continue;
                var seg = l[13];
                if (seg == 'T' && l.Length >= 57)
                {
                    ultimaOcorrencia = l.Substring(15, 2);
                    ultimoNosso = l.Substring(37, 20).Trim();
                }
                else if (seg == 'U' && ultimoNosso is not null && l.Length >= 153)
                {
                    var val = long.TryParse(l.Substring(77, 15), out var c) ? c / 100m : 0m;
                    DateOnly? dt = DateOnly.TryParseExact(l.Substring(137, 8), "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
                    itens.Add(new RetornoCnabItem(ultimoNosso, dt, val, ultimaOcorrencia));
                    ultimoNosso = null;
                }
            }
            return itens;
        }

        // CNAB 400
        foreach (var l in linhas)
        {
            if (l.Length < 266 || l[0] != '1') continue;
            var nosso = l.Substring(62, 10).Trim();
            var oc = l.Substring(108, 2);
            DateOnly? dt = DateOnly.TryParseExact(l.Substring(110, 6), "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            var val = long.TryParse(l.Substring(253, 13), out var c) ? c / 100m : 0m;
            itens.Add(new RetornoCnabItem(nosso, dt, val, oc));
        }
        return itens;
    }

    private static string AjustarTamanho(string linha, int tam)
        => linha.Length >= tam ? linha[..tam] : linha.PadRight(tam, ' ');

    // ------------------------------------------------------------------ Extrato OFX e CSV

    [GeneratedRegex("<STMTTRN>(.*?)</STMTTRN>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex RxStmtTrn();

    private static string TagOfx(string bloco, string tag)
    {
        var m = Regex.Match(bloco, $@"<{tag}>\s*([^<\r\n]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    /// <summary>Lê movimentos bancários de um extrato OFX (SGML 1.x ou XML 2.x).</summary>
    public static IReadOnlyList<MovimentoExtratoImportado> LerExtratoOfx(string conteudo)
    {
        var lista = new List<MovimentoExtratoImportado>();
        var idx = 0;
        foreach (Match m in RxStmtTrn().Matches(conteudo))
        {
            idx++;
            var b = m.Groups[1].Value;
            var dtRaw = Dig(TagOfx(b, "DTPOSTED"));
            if (dtRaw.Length < 8 || !DateOnly.TryParseExact(dtRaw[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                continue;
            var valRaw = TagOfx(b, "TRNAMT").Replace(',', '.');
            if (!decimal.TryParse(valRaw, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var valor) || valor == 0)
                continue;
            var fit = TagOfx(b, "FITID");
            if (string.IsNullOrEmpty(fit)) fit = $"OFX-{data:yyyyMMdd}-{idx}-{Math.Abs(valor):0.00}";
            var memo = TagOfx(b, "MEMO");
            if (string.IsNullOrEmpty(memo)) memo = TagOfx(b, "NAME");
            if (string.IsNullOrEmpty(memo)) memo = "Movimento bancário";
            lista.Add(new MovimentoExtratoImportado(fit, data, memo, Math.Abs(valor), valor >= 0 ? 'C' : 'D'));
        }
        return lista;
    }

    /// <summary>Lê movimentos bancários de um CSV (separado por ';' ou ',': data;historico;valor).</summary>
    public static IReadOnlyList<MovimentoExtratoImportado> LerExtratoCsv(string conteudo)
    {
        var lista = new List<MovimentoExtratoImportado>();
        var linhas = conteudo.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var idx = 0;
        foreach (var raw in linhas)
        {
            idx++;
            var sep = raw.Contains(';') ? ';' : ',';
            var cols = raw.Split(sep).Select(c => c.Trim().Trim('"')).ToArray();
            if (cols.Length < 3) continue;
            if (!DateOnly.TryParseExact(cols[0], ["dd/MM/yyyy", "yyyy-MM-dd", "dd-MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                continue;
            var valTxt = cols[2].Replace("R$", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (valTxt.Contains(',') && valTxt.Contains('.')) valTxt = valTxt.Replace(".", "").Replace(',', '.');
            else if (valTxt.Contains(',')) valTxt = valTxt.Replace(',', '.');
            if (!decimal.TryParse(valTxt, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var valor) || valor == 0)
                continue;
            var hist = string.IsNullOrWhiteSpace(cols[1]) ? "Movimento CSV" : cols[1];
            var fit = $"CSV-{data:yyyyMMdd}-{idx}-{Math.Abs(valor):0.00}";
            lista.Add(new MovimentoExtratoImportado(fit, data, hist, Math.Abs(valor), valor >= 0 ? 'C' : 'D'));
        }
        return lista;
    }
}
