using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vorticis.Domain.Cadastros;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Nfe;

public sealed record ParteNfe(
    string Documento,
    string Nome,
    string? NomeFantasia,
    string? InscricaoEstadual,
    string Uf,
    string MunicipioIbge,
    string Municipio,
    string? Cep = null,
    string? Logradouro = null,
    string? Numero = null,
    string? Bairro = null,
    string? Email = null);

public sealed record ItemNfe(
    string Codigo,
    string Descricao,
    string Ncm,
    string Cfop,
    string Unidade,
    decimal Quantidade,
    decimal ValorUnitario,
    decimal AliquotaIcms = 0,
    decimal AliquotaPis = 0,
    decimal AliquotaCofins = 0,
    string? CstOuCsosn = null,
    decimal AliquotaIpi = 0,
    decimal AliquotaIcmsSt = 0,
    decimal MvaSt = 0)
{
    public decimal ValorBruto => Math.Round(Quantidade * ValorUnitario, 2, MidpointRounding.AwayFromZero);
}

public sealed record DuplicataNfe(string Numero, DateOnly Vencimento, decimal Valor);

public sealed record TransportadoraNfe(
    string Documento,
    string Nome,
    string? InscricaoEstadual = null,
    string? Endereco = null,
    string? Municipio = null,
    string? Uf = null);

public sealed record DadosXmlNfe(
    int Ambiente,
    int TipoEmissao,
    DateTimeOffset Emissao,
    string CodigoNumerico,
    int Serie,
    long Numero,
    string NaturezaOperacao,
    int Crt,
    ParteNfe Emitente,
    ParteNfe Destinatario,
    IReadOnlyList<ItemNfe> Itens,
    ParametrosIbsCbsFiscal? ParametrosIbsCbs = null,
    string? InformacoesComplementares = null,
    string FormaPagamento = "01",
    decimal Frete = 0,
    int ModalidadeFrete = 9,
    decimal Desconto = 0,
    decimal Seguro = 0,
    decimal OutrasDespesas = 0,
    int Finalidade = 1,
    string? ChaveReferenciada = null,
    IReadOnlyList<DuplicataNfe>? Duplicatas = null,
    TransportadoraNfe? Transportadora = null);

public sealed record TotaisGeradosNfe(
    decimal ValorProdutos,
    decimal ValorTotal,
    decimal Icms,
    decimal Pis,
    decimal Cofins,
    decimal Ibs,
    decimal Cbs,
    string? CstIbsCbs,
    string? ClassTribIbsCbs,
    decimal Ipi = 0,
    decimal IcmsSt = 0,
    decimal Frete = 0);

public sealed record RespostaAutorizacaoNfe(
    int CStat,
    string Motivo,
    string? Protocolo,
    string? Chave,
    DateTimeOffset? RecebidoEm,
    string? ProtXml,
    string XmlRetorno)
{
    public bool Autorizado => CStat is 100 or 150;
    public bool SefazIndisponivel => CStat is 108 or 109;
}

public sealed record RespostaEventoNfe(
    int CStat,
    string Motivo,
    string? Protocolo,
    string? EventoXml,
    string XmlRetorno)
{
    public bool Registrado => CStat is 135 or 136;
}

/// <summary>Endereços oficiais da SEFAZ para NF-e 4.00 (NFeAutorizacao4 e NFeRecepcaoEvento4), incluindo contingência SVC-AN (6) e SVC-RS (7).</summary>
public sealed record RespostaConsultaNfe(int CStat, string Motivo, string? Protocolo, string XmlRetorno)
{
    public bool Autorizada => CStat == 100;
    public bool Cancelada => CStat is 101 or 151;
    public bool Denegada => CStat is 110 or 301 or 302;
}

public sealed record RespostaInutilizacaoNfe(int CStat, string Motivo, string? Protocolo, string XmlRetorno)
{
    public bool Inutilizada => CStat == 102;
}

public static class EndpointsNfeSefaz
{
    public const string ServicoConsulta = "ConsultaProtocolo4";
    public const string ServicoInutilizacao = "Inutilizacao4";

    /// <summary>
    /// Endereço dos serviços de consulta de situação e de inutilização, derivado do endereço do evento da mesma autorizadora
    /// (os serviços ficam lado a lado em cada SEFAZ). Confirmar no portal da UF ao ir para produção.
    /// </summary>
    public static Uri UrlServico(string uf, int ambiente, int tipoEmissao, string servico)
    {
        var url = UrlEvento(uf, ambiente, tipoEmissao).ToString();
        var consulta = servico == ServicoConsulta;
        url = System.Text.RegularExpressions.Regex.Replace(url, "recepcaoevento/recepcaoevento4", consulta ? "NfeConsulta/NfeConsulta4" : "nfeinutilizacao/nfeinutilizacao4",
                                                          System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        url = System.Text.RegularExpressions.Regex.Replace(url, "(R)ecepcao(E)vento4|recepcaoevento4", m =>
        {
            var maiusculo = m.Value[0] == 'R';
            var nome = servico;
            return maiusculo ? nome : nome.ToLowerInvariant();
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return new Uri(url);
    }

    public const int EmissaoNormal = 1;
    public const int ContingenciaSvcAn = 6;
    public const int ContingenciaSvcRs = 7;

    private static readonly HashSet<string> UfsSvcRs = new(StringComparer.OrdinalIgnoreCase)
    {
        "AM", "BA", "GO", "MA", "MS", "MT", "PE", "PR",
    };

    /// <summary>Contingência SVC oficial da NF-e para a UF do emitente: 7 = SVC-RS, 6 = SVC-AN.</summary>
    public static int TipoContingenciaSvc(string uf)
        => UfsSvcRs.Contains((uf ?? "").Trim()) ? ContingenciaSvcRs : ContingenciaSvcAn;

    public static string NomeAutorizador(string uf, int tipoEmissao)
    {
        var u = (uf ?? "").Trim().ToUpperInvariant();
        return tipoEmissao switch
        {
            ContingenciaSvcAn => "SVC-AN",
            ContingenciaSvcRs => "SVC-RS",
            _ => u is "SP" or "MG" or "PR" or "RS" or "BA" or "PE" or "GO" or "MT" or "MS" or "AM" ? u : u == "MA" ? "SVAN" : "SVRS",
        };
    }

    public static Uri UrlAutorizacao(string uf, int ambiente, int tipoEmissao = EmissaoNormal)
    {
        var prod = ambiente == 1;
        if (tipoEmissao == ContingenciaSvcAn)
            return new(prod
                ? "https://www.sefazvirtual.fazenda.gov.br/NFeAutorizacao4/NFeAutorizacao4.asmx"
                : "https://hom.sefazvirtual.fazenda.gov.br/NFeAutorizacao4/NFeAutorizacao4.asmx");
        if (tipoEmissao == ContingenciaSvcRs)
            return new(prod
                ? "https://nfe.svrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx"
                : "https://nfe-homologacao.svrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx");

        return (uf ?? "").Trim().ToUpperInvariant() switch
        {
            "SP" => new(prod
                ? "https://nfe.fazenda.sp.gov.br/ws/nfeautorizacao4.asmx"
                : "https://homologacao.nfe.fazenda.sp.gov.br/ws/nfeautorizacao4.asmx"),
            "MG" => new(prod
                ? "https://nfe.fazenda.mg.gov.br/nfe2/services/NFeAutorizacao4"
                : "https://hnfe.fazenda.mg.gov.br/nfe2/services/NFeAutorizacao4"),
            "PR" => new(prod
                ? "https://nfe.sefa.pr.gov.br/nfe/NFeAutorizacao4"
                : "https://homologacao.nfe.sefa.pr.gov.br/nfe/NFeAutorizacao4"),
            "RS" => new(prod
                ? "https://nfe.sefazrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx"
                : "https://nfe-homologacao.sefazrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx"),
            "BA" => new(prod
                ? "https://nfe.sefaz.ba.gov.br/webservices/NFeAutorizacao4/NFeAutorizacao4.asmx"
                : "https://hnfe.sefaz.ba.gov.br/webservices/NFeAutorizacao4/NFeAutorizacao4.asmx"),
            "PE" => new(prod
                ? "https://nfe.sefaz.pe.gov.br/nfe-service/services/NFeAutorizacao4"
                : "https://nfehomolog.sefaz.pe.gov.br/nfe-service/services/NFeAutorizacao4"),
            "GO" => new(prod
                ? "https://nfe.sefaz.go.gov.br/nfe/services/NFeAutorizacao4"
                : "https://homolog.sefaz.go.gov.br/nfe/services/NFeAutorizacao4"),
            "MT" => new(prod
                ? "https://nfe.sefaz.mt.gov.br/nfews/v2/services/NfeAutorizacao4"
                : "https://homologacao.sefaz.mt.gov.br/nfews/v2/services/NfeAutorizacao4"),
            "MS" => new(prod
                ? "https://nfe.sefaz.ms.gov.br/ws/NFeAutorizacao4"
                : "https://hom.nfe.sefaz.ms.gov.br/ws/NFeAutorizacao4"),
            "AM" => new(prod
                ? "https://nfe.sefaz.am.gov.br/services2/services/NfeAutorizacao4"
                : "https://homnfe.sefaz.am.gov.br/services2/services/NfeAutorizacao4"),
            "MA" => new(prod
                ? "https://www.sefazvirtual.fazenda.gov.br/NFeAutorizacao4/NFeAutorizacao4.asmx"
                : "https://hom.sefazvirtual.fazenda.gov.br/NFeAutorizacao4/NFeAutorizacao4.asmx"),
            _ => new(prod
                ? "https://nfe.svrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx"
                : "https://nfe-homologacao.svrs.rs.gov.br/ws/NfeAutorizacao/NFeAutorizacao4.asmx"),
        };
    }

    public static Uri UrlEvento(string uf, int ambiente, int tipoEmissao = EmissaoNormal)
    {
        var prod = ambiente == 1;
        if (tipoEmissao == ContingenciaSvcAn)
            return new(prod
                ? "https://www.sefazvirtual.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"
                : "https://hom.sefazvirtual.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx");
        if (tipoEmissao == ContingenciaSvcRs)
            return new(prod
                ? "https://nfe.svrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx"
                : "https://nfe-homologacao.svrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx");

        return (uf ?? "").Trim().ToUpperInvariant() switch
        {
            "SP" => new(prod
                ? "https://nfe.fazenda.sp.gov.br/ws/nferecepcaoevento4.asmx"
                : "https://homologacao.nfe.fazenda.sp.gov.br/ws/nferecepcaoevento4.asmx"),
            "MG" => new(prod
                ? "https://nfe.fazenda.mg.gov.br/nfe2/services/NFeRecepcaoEvento4"
                : "https://hnfe.fazenda.mg.gov.br/nfe2/services/NFeRecepcaoEvento4"),
            "PR" => new(prod
                ? "https://nfe.sefa.pr.gov.br/nfe/NFeRecepcaoEvento4"
                : "https://homologacao.nfe.sefa.pr.gov.br/nfe/NFeRecepcaoEvento4"),
            "RS" => new(prod
                ? "https://nfe.sefazrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx"
                : "https://nfe-homologacao.sefazrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx"),
            "BA" => new(prod
                ? "https://nfe.sefaz.ba.gov.br/webservices/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"
                : "https://hnfe.sefaz.ba.gov.br/webservices/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"),
            "PE" => new(prod
                ? "https://nfe.sefaz.pe.gov.br/nfe-service/services/NFeRecepcaoEvento4"
                : "https://nfehomolog.sefaz.pe.gov.br/nfe-service/services/NFeRecepcaoEvento4"),
            "GO" => new(prod
                ? "https://nfe.sefaz.go.gov.br/nfe/services/NFeRecepcaoEvento4"
                : "https://homolog.sefaz.go.gov.br/nfe/services/NFeRecepcaoEvento4"),
            "MT" => new(prod
                ? "https://nfe.sefaz.mt.gov.br/nfews/v2/services/RecepcaoEvento4"
                : "https://homologacao.sefaz.mt.gov.br/nfews/v2/services/RecepcaoEvento4"),
            "MS" => new(prod
                ? "https://nfe.sefaz.ms.gov.br/ws/NFeRecepcaoEvento4"
                : "https://hom.nfe.sefaz.ms.gov.br/ws/NFeRecepcaoEvento4"),
            "AM" => new(prod
                ? "https://nfe.sefaz.am.gov.br/services2/services/RecepcaoEvento4"
                : "https://homnfe.sefaz.am.gov.br/services2/services/RecepcaoEvento4"),
            "MA" => new(prod
                ? "https://www.sefazvirtual.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"
                : "https://hom.sefazvirtual.fazenda.gov.br/NFeRecepcaoEvento4/NFeRecepcaoEvento4.asmx"),
            _ => new(prod
                ? "https://nfe.svrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx"
                : "https://nfe-homologacao.svrs.rs.gov.br/ws/recepcaoevento/recepcaoevento4.asmx"),
        };
    }
}

/// <summary>Geração e assinatura de XML da NF-e 4.00 (modelo 55, com IBS/CBS EC 132/2023), evento de cancelamento (110111) e leitura dos retornos SOAP.</summary>
public static class GeradorNfeSefaz
{
    public const string Ns = ClienteNfe.NsNfe;
    public const string ModeloNfe = "55";
    public const string NomeHomologacao = "NF-E EMITIDA EM AMBIENTE DE HOMOLOGACAO - SEM VALOR FISCAL";

    private static string Dig(string? s) => new((s ?? "").Where(char.IsAsciiDigit).ToArray());
    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static string F2(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string F4(decimal v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
    private static string DataIso(DateTimeOffset d) => d.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string Txt(string? s, string padrao, int max)
    {
        var t = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length == 0) t = padrao;
        return t.Length > max ? t[..max] : t;
    }

    private static string? Opt(string? s, int max)
    {
        var t = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length == 0 ? null : t.Length > max ? t[..max] : t;
    }

    public static string GerarCodigoNumerico() => RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString("D8", CultureInfo.InvariantCulture);

    public static int DigitoChave(string chave43)
    {
        var soma = 0;
        var peso = 2;
        for (var i = chave43.Length - 1; i >= 0; i--)
        {
            soma += (chave43[i] - '0') * peso;
            peso = peso == 9 ? 2 : peso + 1;
        }
        var resto = soma % 11;
        return resto is 0 or 1 ? 0 : 11 - resto;
    }

    public static string MontarChave(int codigoUf, DateTimeOffset emissao, string cnpj, int serie, long numero, int tipoEmissao, string codigoNumerico)
    {
        var cnpjLimpo = Dig(cnpj).PadLeft(14, '0')[..14];
        var cod = (Dig(codigoNumerico) is { Length: > 0 } d ? d : "12345678").PadLeft(8, '0')[..8];
        var c43 = string.Create(CultureInfo.InvariantCulture,
            $"{codigoUf:00}{emissao:yyMM}{cnpjLimpo}{ModeloNfe}{serie:000}{numero:000000000}{tipoEmissao}{cod}");
        return c43 + DigitoChave(c43);
    }

    public static IReadOnlyList<string> Validar(DadosXmlNfe d)
    {
        var e = new List<string>();
        if (d.Ambiente is not (1 or 2)) e.Add("Ambiente inválido (1 = produção, 2 = homologação).");
        if (d.TipoEmissao is not (1 or 6 or 7)) e.Add("Tipo de emissão inválido (1 normal, 6 SVC-AN, 7 SVC-RS).");
        if (d.Serie is < 1 or > 999) e.Add("Série da NF-e deve estar entre 1 e 999.");
        if (d.Numero is < 1 or > 999_999_999) e.Add("Número da NF-e deve estar entre 1 e 999.999.999.");
        if (string.IsNullOrWhiteSpace(d.NaturezaOperacao)) e.Add("Informe a natureza da operação.");
        if (d.Crt is < 1 or > 4) e.Add("CRT inválido (1 Simples Nacional, 2 excesso sublimite, 3 Regime Normal, 4 MEI).");
        var cnpjEmit = Dig(d.Emitente.Documento);
        if (cnpjEmit.Length != 14 || !Cnpj.Valido(cnpjEmit)) e.Add("CNPJ do emitente inválido.");
        if (CodigosUf.De(d.Emitente.Uf) is null) e.Add("UF do emitente inválida.");
        if (Dig(d.Emitente.MunicipioIbge).Length != 7) e.Add("Código IBGE do município do emitente deve ter 7 dígitos.");
        var docDest = Dig(d.Destinatario.Documento);
        if (docDest.Length is not (11 or 14)) e.Add("CPF/CNPJ do destinatário inválido.");
        else if (docDest.Length == 14 && !Cnpj.Valido(docDest)) e.Add("CNPJ do destinatário inválido.");
        if (string.IsNullOrWhiteSpace(d.Destinatario.Nome)) e.Add("Nome do destinatário é obrigatório.");
        if (CodigosUf.De(d.Destinatario.Uf) is null) e.Add("UF do destinatário inválida.");
        if (Dig(d.Destinatario.MunicipioIbge).Length != 7) e.Add("Código IBGE do município do destinatário deve ter 7 dígitos.");
        if (d.Itens.Count == 0) e.Add("Inclua pelo menos um item na NF-e.");
        for (var i = 0; i < d.Itens.Count; i++)
        {
            var it = d.Itens[i];
            var p = $"Item {i + 1}: ";
            if (string.IsNullOrWhiteSpace(it.Descricao)) e.Add(p + "descrição é obrigatória.");
            if (Dig(it.Ncm).Length != 8) e.Add(p + "NCM deve ter 8 dígitos (use 00000000 para item sem NCM).");
            if (Dig(it.Cfop).Length != 4) e.Add(p + "CFOP deve ter 4 dígitos.");
            if (it.Quantidade <= 0) e.Add(p + "quantidade deve ser maior que zero.");
            if (it.ValorUnitario <= 0) e.Add(p + "valor unitário deve ser maior que zero.");
            if (it.AliquotaIcms is < 0 or > 100 || it.AliquotaPis is < 0 or > 100 || it.AliquotaCofins is < 0 or > 100
                || it.AliquotaIpi is < 0 or > 100 || it.AliquotaIcmsSt is < 0 or > 100 || it.MvaSt is < 0 or > 1000)
                e.Add(p + "alíquotas devem estar entre 0% e 100% (MVA até 1000%).");
        }
        if (d.Frete < 0 || d.Desconto < 0 || d.Seguro < 0 || d.OutrasDespesas < 0)
            e.Add("Frete, desconto, seguro e outras despesas não podem ser negativos.");
        if (d.ModalidadeFrete is not (>= 0 and <= 4 or 9)) e.Add("Modalidade de frete inválida (0 a 4 ou 9).");
        if (d.Finalidade is < 1 or > 4) e.Add("Finalidade da NF-e inválida (1 Normal, 2 Complementar, 3 Ajuste, 4 Devolução).");
        if (d.Finalidade == 4 && Dig(d.ChaveReferenciada).Length != 44)
            e.Add("NF-e de devolução exige a chave de acesso (44 dígitos) da nota referenciada.");
        if (!string.IsNullOrWhiteSpace(d.ChaveReferenciada) && Dig(d.ChaveReferenciada).Length != 44)
            e.Add("A chave da NF-e referenciada deve ter 44 dígitos.");
        return e;
    }

    public static (string Chave, string Xml, TotaisGeradosNfe Totais) GerarXmlNfe(DadosXmlNfe d)
    {
        var erros = Validar(d);
        if (erros.Count > 0) throw new ArgumentException(string.Join(" ", erros));

        var codUf = CodigosUf.De(d.Emitente.Uf)!.Value;
        var codNum = (Dig(d.CodigoNumerico) is { Length: > 0 } cn ? cn : "12345678").PadLeft(8, '0')[..8];
        var chave = MontarChave(codUf, d.Emissao, d.Emitente.Documento, d.Serie, d.Numero, d.TipoEmissao, codNum);

        XNamespace ns = Ns;
        XElement E(string nome, params object?[] conteudo) => new(ns + nome, conteudo.Where(c => c is not null)!);

        var ufEmit = d.Emitente.Uf.Trim().ToUpperInvariant();
        var ufDest = d.Destinatario.Uf.Trim().ToUpperInvariant();
        var idDest = string.Equals(ufEmit, ufDest, StringComparison.OrdinalIgnoreCase) ? "1" : "2";
        var docDest = Dig(d.Destinatario.Documento);
        var ieDestDig = Dig(d.Destinatario.InscricaoEstadual);
        var contribuinteDest = docDest.Length == 14 && ieDestDig.Length >= 2 &&
                               !string.Equals(d.Destinatario.InscricaoEstadual?.Trim(), "ISENTO", StringComparison.OrdinalIgnoreCase);

        var ide = E("ide",
            E("cUF", codUf.ToString("00", CultureInfo.InvariantCulture)),
            E("cNF", codNum),
            E("natOp", Txt(d.NaturezaOperacao, "VENDA DE MERCADORIA", 60)),
            E("mod", ModeloNfe),
            E("serie", d.Serie.ToString(CultureInfo.InvariantCulture)),
            E("nNF", d.Numero.ToString(CultureInfo.InvariantCulture)),
            E("dhEmi", DataIso(d.Emissao)),
            E("tpNF", "1"),
            E("idDest", idDest),
            E("cMunFG", Dig(d.Emitente.MunicipioIbge)),
            E("tpImp", "1"),
            E("tpEmis", d.TipoEmissao.ToString(CultureInfo.InvariantCulture)),
            E("cDV", chave[^1].ToString()),
            E("tpAmb", d.Ambiente.ToString(CultureInfo.InvariantCulture)),
            E("finNFe", (d.Finalidade is >= 1 and <= 4 ? d.Finalidade : 1).ToString(CultureInfo.InvariantCulture)),
            E("indFinal", contribuinteDest ? "0" : "1"),
            E("indPres", "1"),
            E("procEmi", "0"),
            E("verProc", "Vorticis 0.20"));

        if (d.TipoEmissao is EndpointsNfeSefaz.ContingenciaSvcAn or EndpointsNfeSefaz.ContingenciaSvcRs)
        {
            ide.Add(E("dhCont", DataIso(d.Emissao)));
            ide.Add(E("xJust", "INDISPONIBILIDADE TEMPORARIA DA SEFAZ AUTORIZADORA DE ORIGEM"));
        }
        if (Dig(d.ChaveReferenciada) is { Length: 44 } refChave)
            ide.Add(E("NFref", E("refNFe", refChave)));

        XElement Endereco(string tag, ParteNfe p) => E(tag,
            E("xLgr", Txt(p.Logradouro, "NAO INFORMADO", 60)),
            E("nro", Txt(p.Numero, "S/N", 60)),
            E("xBairro", Txt(p.Bairro, "CENTRO", 60)),
            E("cMun", Dig(p.MunicipioIbge).PadLeft(7, '0')[..7]),
            E("xMun", Txt(p.Municipio, "MUNICIPIO", 60)),
            E("UF", p.Uf.Trim().ToUpperInvariant()),
            E("CEP", (Dig(p.Cep) is { Length: 8 } cep ? cep : "01001000")),
            E("cPais", "1058"),
            E("xPais", "BRASIL"));

        var ieEmit = Dig(d.Emitente.InscricaoEstadual);
        var emit = E("emit",
            E("CNPJ", Dig(d.Emitente.Documento)),
            E("xNome", Txt(d.Emitente.Nome, "EMITENTE", 60)),
            Opt(d.Emitente.NomeFantasia, 60) is { } fant ? E("xFant", fant) : null,
            Endereco("enderEmit", d.Emitente),
            E("IE", ieEmit.Length >= 2 ? ieEmit : "ISENTO"),
            E("CRT", d.Crt.ToString(CultureInfo.InvariantCulture)));

        var dest = E("dest",
            docDest.Length == 11 ? E("CPF", docDest) : E("CNPJ", docDest),
            E("xNome", d.Ambiente == 2 ? NomeHomologacao : Txt(d.Destinatario.Nome, "DESTINATARIO", 60)),
            Endereco("enderDest", d.Destinatario),
            E("indIEDest", contribuinteDest ? "1" : "9"),
            contribuinteDest ? E("IE", ieDestDig) : null,
            Opt(d.Destinatario.Email, 60) is { } em ? E("email", em) : null);

        var simples = d.Crt is 1 or 4;
        var dets = new List<XElement>();
        decimal totProd = 0m, totBcIcms = 0m, totIcms = 0m, totPis = 0m, totCofins = 0m, totIbsUf = 0m, totIbsMun = 0m, totCbs = 0m, totIpi = 0m, totBcSt = 0m, totSt = 0m, totFrete = 0m, totDesc = 0m, totSeg = 0m, totOutro = 0m;
        var incluirIbs = d.ParametrosIbsCbs is { IncluirNoXml: true };

        for (var i = 0; i < d.Itens.Count; i++)
        {
            var it = d.Itens[i];
            var vProd = it.ValorBruto;
            totProd += vProd;
            var brutoTotal = d.Itens.Sum(x => x.ValorBruto);
            var freteItem = d.Frete <= 0 || brutoTotal <= 0 ? 0m
                : i == d.Itens.Count - 1 ? R2(d.Frete - totFrete)
                : R2(d.Frete * vProd / brutoTotal);
            totFrete += freteItem;
            var descItem = d.Desconto <= 0 || brutoTotal <= 0 ? 0m
                : i == d.Itens.Count - 1 ? R2(d.Desconto - totDesc) : R2(d.Desconto * vProd / brutoTotal);
            totDesc += descItem;
            var segItem = d.Seguro <= 0 || brutoTotal <= 0 ? 0m
                : i == d.Itens.Count - 1 ? R2(d.Seguro - totSeg) : R2(d.Seguro * vProd / brutoTotal);
            totSeg += segItem;
            var outroItem = d.OutrasDespesas <= 0 || brutoTotal <= 0 ? 0m
                : i == d.Itens.Count - 1 ? R2(d.OutrasDespesas - totOutro) : R2(d.OutrasDespesas * vProd / brutoTotal);
            totOutro += outroItem;
            var vIpi = it.AliquotaIpi > 0 ? R2(vProd * it.AliquotaIpi / 100m) : 0m;
            totIpi += vIpi;
            var baseIcms = Math.Max(0m, vProd + freteItem + segItem + outroItem - descItem);

            XElement icmsGrupo;
            if (simples)
            {
                var csosn = Dig(it.CstOuCsosn) is { Length: 3 } c3 ? c3 : "102";
                icmsGrupo = E("ICMSSN102", E("orig", "0"), E("CSOSN", csosn));
            }
            else if (it.AliquotaIcms > 0)
            {
                var vIcms = R2(baseIcms * it.AliquotaIcms / 100m);
                totBcIcms += baseIcms;
                totIcms += vIcms;
                if (it.AliquotaIcmsSt > 0)
                {
                    var bcSt = R2((baseIcms + vIpi) * (1m + it.MvaSt / 100m));
                    var vSt = Math.Max(0m, R2(bcSt * it.AliquotaIcmsSt / 100m) - vIcms);
                    totBcSt += bcSt;
                    totSt += vSt;
                    icmsGrupo = E("ICMS10",
                        E("orig", "0"),
                        E("CST", "10"),
                        E("modBC", "3"),
                        E("vBC", F2(baseIcms)),
                        E("pICMS", F4(it.AliquotaIcms)),
                        E("vICMS", F2(vIcms)),
                        E("modBCST", "4"),
                        E("pMVAST", F4(it.MvaSt)),
                        E("vBCST", F2(bcSt)),
                        E("pICMSST", F4(it.AliquotaIcmsSt)),
                        E("vICMSST", F2(vSt)));
                }
                else
                icmsGrupo = E("ICMS00",
                    E("orig", "0"),
                    E("CST", "00"),
                    E("modBC", "3"),
                    E("vBC", F2(baseIcms)),
                    E("pICMS", F4(it.AliquotaIcms)),
                    E("vICMS", F2(vIcms)));
            }
            else
            {
                var cst = Dig(it.CstOuCsosn) is { Length: 2 } c2 ? c2 : "40";
                icmsGrupo = E("ICMS40", E("orig", "0"), E("CST", cst));
            }

            XElement pisGrupo;
            if (it.AliquotaPis > 0)
            {
                var vPis = R2(vProd * it.AliquotaPis / 100m);
                totPis += vPis;
                pisGrupo = E("PISAliq", E("CST", "01"), E("vBC", F2(vProd)), E("pPIS", F4(it.AliquotaPis)), E("vPIS", F2(vPis)));
            }
            else pisGrupo = E("PISNT", E("CST", "07"));

            XElement cofinsGrupo;
            if (it.AliquotaCofins > 0)
            {
                var vCofins = R2(vProd * it.AliquotaCofins / 100m);
                totCofins += vCofins;
                cofinsGrupo = E("COFINSAliq", E("CST", "01"), E("vBC", F2(vProd)), E("pCOFINS", F4(it.AliquotaCofins)), E("vCOFINS", F2(vCofins)));
            }
            else cofinsGrupo = E("COFINSNT", E("CST", "07"));

            XElement? ibsEl = null;
            if (incluirIbs)
            {
                var calc = CalculadoraIbsCbsFiscal.Calcular(vProd, d.ParametrosIbsCbs!);
                totIbsUf += calc.IbsUf;
                totIbsMun += calc.IbsMun;
                totCbs += calc.Cbs;
                ibsEl = CalculadoraIbsCbsFiscal.ElementoXml(ns, calc);
            }

            var und = Txt(it.Unidade, "UN", 6).ToUpperInvariant();
            var descProd = d.Ambiente == 2 && i == 0
                ? "NOTA FISCAL EMITIDA EM AMBIENTE DE HOMOLOGACAO - SEM VALOR FISCAL"
                : Txt(it.Descricao, "PRODUTO", 120);

            dets.Add(new XElement(ns + "det", new XAttribute("nItem", i + 1),
                E("prod",
                    E("cProd", Txt(it.Codigo, (i + 1).ToString(CultureInfo.InvariantCulture), 60)),
                    E("cEAN", "SEM GTIN"),
                    E("xProd", descProd),
                    E("NCM", Dig(it.Ncm)),
                    E("CFOP", Dig(it.Cfop)),
                    E("uCom", und),
                    E("qCom", F4(it.Quantidade)),
                    E("vUnCom", F4(it.ValorUnitario)),
                    E("vProd", F2(vProd)),
                    E("cEANTrib", "SEM GTIN"),
                    E("uTrib", und),
                    E("qTrib", F4(it.Quantidade)),
                    E("vUnTrib", F4(it.ValorUnitario)),
                    freteItem > 0 ? E("vFrete", F2(freteItem)) : null,
                    segItem > 0 ? E("vSeg", F2(segItem)) : null,
                    descItem > 0 ? E("vDesc", F2(descItem)) : null,
                    outroItem > 0 ? E("vOutro", F2(outroItem)) : null,
                    E("indTot", "1")),
                E("imposto",
                    E("ICMS", icmsGrupo),
                    vIpi > 0 ? E("IPI", E("cEnq", "999"), E("IPITrib", E("CST", "50"), E("vBC", F2(vProd)), E("pIPI", F4(it.AliquotaIpi)), E("vIPI", F2(vIpi)))) : null,
                    E("PIS", pisGrupo),
                    E("COFINS", cofinsGrupo),
                    ibsEl)));
        }

        var totNf = Math.Max(0m, totProd + totFrete + totSeg + totOutro + totIpi + totSt - totDesc);
        var totalEl = E("total",
            E("ICMSTot",
                E("vBC", F2(totBcIcms)),
                E("vICMS", F2(totIcms)),
                E("vICMSDeson", "0.00"),
                E("vFCP", "0.00"),
                E("vBCST", F2(totBcSt)),
                E("vST", F2(totSt)),
                E("vFCPST", "0.00"),
                E("vFCPSTRet", "0.00"),
                E("vProd", F2(totProd)),
                E("vFrete", F2(totFrete)),
                E("vSeg", F2(totSeg)),
                E("vDesc", F2(totDesc)),
                E("vII", "0.00"),
                E("vIPI", F2(totIpi)),
                E("vIPIDevol", "0.00"),
                E("vPIS", F2(totPis)),
                E("vCOFINS", F2(totCofins)),
                E("vOutro", F2(totOutro)),
                E("vNF", F2(totNf))),
            incluirIbs
                ? E("IBSCBSTot",
                    E("vBCIBSCBS", F2(totProd)),
                    E("gIBS",
                        E("vIBSUF", F2(totIbsUf)),
                        E("vIBSMun", F2(totIbsMun)),
                        E("vIBS", F2(totIbsUf + totIbsMun))),
                    E("gCBS", E("vCBS", F2(totCbs))))
                : null);

        var tPag = Dig(d.FormaPagamento) is { Length: 2 } fp ? fp : "01";
        var infNfe = new XElement(ns + "infNFe",
            new XAttribute("versao", "4.00"),
            new XAttribute("Id", "NFe" + chave),
            ide, emit, dest);
        foreach (var det in dets) infNfe.Add(det);
        infNfe.Add(totalEl);
        XElement? transpEl = null;
        if (d.Transportadora is { } tr && !string.IsNullOrWhiteSpace(tr.Nome))
        {
            var docTr = Dig(tr.Documento);
            transpEl = E("transporta",
                docTr.Length == 14 ? E("CNPJ", docTr) : docTr.Length == 11 ? E("CPF", docTr) : null,
                E("xNome", Txt(tr.Nome, "", 60)),
                Dig(tr.InscricaoEstadual) is { Length: >= 2 } ieTr ? E("IE", ieTr) : null,
                Opt(tr.Endereco, 60) is { } endTr ? E("xEnder", endTr) : null,
                Opt(tr.Municipio, 60) is { } munTr ? E("xMun", munTr) : null,
                Opt(tr.Uf, 2) is { } ufTr ? E("UF", ufTr.ToUpperInvariant()) : null);
        }
        infNfe.Add(E("transp",
            E("modFrete", (d.ModalidadeFrete is >= 0 and <= 4 or 9 ? d.ModalidadeFrete : 9).ToString(CultureInfo.InvariantCulture)),
            transpEl));
        if (d.Duplicatas is { Count: > 0 } dups)
        {
            var cobr = E("cobr", E("fat", E("nFat", d.Numero.ToString(CultureInfo.InvariantCulture)), E("vOrig", F2(totNf)), E("vDesc", F2(totDesc)), E("vLiq", F2(totNf))));
            foreach (var dup in dups)
                cobr.Add(E("dup", E("nDup", Txt(dup.Numero, "001", 60)), E("dVenc", dup.Vencimento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), E("vDup", F2(dup.Valor))));
            infNfe.Add(cobr);
        }
        infNfe.Add(E("pag", E("detPag", E("tPag", tPag), E("vPag", F2(totNf)))));
        if (Opt(d.InformacoesComplementares, 5000) is { } infCpl)
            infNfe.Add(E("infAdic", E("infCpl", infCpl)));

        var nfe = new XElement(ns + "NFe", infNfe);
        var totais = new TotaisGeradosNfe(totProd, totNf, totIcms, totPis, totCofins, totIbsUf + totIbsMun, totCbs,
                                          incluirIbs ? d.ParametrosIbsCbs!.Cst : null, incluirIbs ? d.ParametrosIbsCbs!.ClassTrib : null, totIpi, totSt, totFrete);
        return (chave, nfe.ToString(SaveOptions.DisableFormatting), totais);
    }

    public static string MontarEnviNfe(string idLote, string xmlNfeAssinado)
    {
        var lote = (Dig(idLote) is { Length: > 0 } l ? l : "1");
        if (lote.Length > 15) lote = lote[..15];
        XNamespace ns = Ns;
        var envi = new XElement(ns + "enviNFe",
            new XAttribute("versao", "4.00"),
            new XElement(ns + "idLote", lote),
            new XElement(ns + "indSinc", "1"),
            XElement.Parse(xmlNfeAssinado));
        return envi.ToString(SaveOptions.DisableFormatting);
    }

    public static string MontarNfeProc(string xmlNfeAssinado, string protNfeXml)
    {
        XNamespace ns = Ns;
        var proc = new XElement(ns + "nfeProc",
            new XAttribute("versao", "4.00"),
            XElement.Parse(xmlNfeAssinado),
            XElement.Parse(protNfeXml));
        return proc.ToString(SaveOptions.DisableFormatting);
    }

    public static (string Id, string XmlEvento) GerarEventoCancelamento(
        int codigoUf, int ambiente, string cnpjEmitente, string chaveNfe, string protocoloAutorizacao, string justificativa, DateTimeOffset dataHora)
    {
        var chave = Dig(chaveNfe);
        if (chave.Length != 44) throw new ArgumentException("A chave de acesso da NF-e deve ter 44 dígitos.");
        var cnpj = Dig(cnpjEmitente);
        if (cnpj.Length != 14) throw new ArgumentException("CNPJ do emitente inválido.");
        var prot = Dig(protocoloAutorizacao);
        if (prot.Length == 0) throw new ArgumentException("Protocolo de autorização da NF-e ausente.");
        var just = Txt(justificativa, "", 255);
        if (just.Length < 15) throw new ArgumentException("A justificativa do cancelamento deve ter pelo menos 15 caracteres.");

        XNamespace ns = Ns;
        var id = $"ID110111{chave}01";
        var evento = new XElement(ns + "evento",
            new XAttribute("versao", "1.00"),
            new XElement(ns + "infEvento",
                new XAttribute("Id", id),
                new XElement(ns + "cOrgao", codigoUf.ToString("00", CultureInfo.InvariantCulture)),
                new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "CNPJ", cnpj),
                new XElement(ns + "chNFe", chave),
                new XElement(ns + "dhEvento", DataIso(dataHora)),
                new XElement(ns + "tpEvento", "110111"),
                new XElement(ns + "nSeqEvento", "1"),
                new XElement(ns + "verEvento", "1.00"),
                new XElement(ns + "detEvento",
                    new XAttribute("versao", "1.00"),
                    new XElement(ns + "descEvento", "Cancelamento"),
                    new XElement(ns + "nProt", prot),
                    new XElement(ns + "xJust", just))));
        return (id, evento.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>Carta de Correção Eletrônica (110110) da NF-e; só corrige dados que não alterem valores, destinatário ou datas.</summary>
    public static (string Id, string XmlEvento) GerarEventoCartaCorrecao(
        int codigoUf, int ambiente, string cnpjEmitente, string chaveNfe, int sequencia, string correcao, DateTimeOffset dataHora)
    {
        var chave = Dig(chaveNfe);
        if (chave.Length != 44) throw new ArgumentException("A chave de acesso da NF-e deve ter 44 dígitos.");
        var cnpj = Dig(cnpjEmitente);
        if (cnpj.Length != 14) throw new ArgumentException("CNPJ do emitente inválido.");
        if (sequencia is < 1 or > 20) throw new ArgumentException("A NF-e aceita no máximo 20 cartas de correção.");
        var texto = Txt(correcao, "", 1000);
        if (texto.Length < 15) throw new ArgumentException("O texto da correção deve ter pelo menos 15 caracteres.");

        XNamespace ns = Ns;
        var id = $"ID110110{chave}{sequencia:00}";
        var evento = new XElement(ns + "evento",
            new XAttribute("versao", "1.00"),
            new XElement(ns + "infEvento",
                new XAttribute("Id", id),
                new XElement(ns + "cOrgao", codigoUf.ToString("00", CultureInfo.InvariantCulture)),
                new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "CNPJ", cnpj),
                new XElement(ns + "chNFe", chave),
                new XElement(ns + "dhEvento", DataIso(dataHora)),
                new XElement(ns + "tpEvento", "110110"),
                new XElement(ns + "nSeqEvento", sequencia.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "verEvento", "1.00"),
                new XElement(ns + "detEvento",
                    new XAttribute("versao", "1.00"),
                    new XElement(ns + "descEvento", "Carta de Correcao"),
                    new XElement(ns + "xCorrecao", texto),
                    new XElement(ns + "xCondUso", CondicaoUsoCartaCorrecao))));
        return (id, evento.ToString(SaveOptions.DisableFormatting));
    }

    public const string CondicaoUsoCartaCorrecao =
        "A Carta de Correcao e disciplinada pelo paragrafo 1o-A do art. 7o do Convenio S/N, de 15 de dezembro de 1970 e pode ser utilizada para regularizacao de erro ocorrido na emissao de documento fiscal, desde que o erro nao esteja relacionado com: I - as variaveis que determinam o valor do imposto tais como: base de calculo, aliquota, diferenca de preco, quantidade, valor da operacao ou da prestacao; II - a correcao de dados cadastrais que implique mudanca do remetente ou do destinatario; III - a data de emissao ou de saida.";

    /// <summary>Consulta de situação da NF-e pela chave de acesso (consSitNFe 4.00).</summary>
    public static string MontarConsSit(int ambiente, string chaveNfe)
    {
        var chave = Dig(chaveNfe);
        if (chave.Length != 44) throw new ArgumentException("A chave de acesso da NF-e deve ter 44 dígitos.");
        XNamespace ns = Ns;
        return new XElement(ns + "consSitNFe", new XAttribute("versao", "4.00"),
            new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
            new XElement(ns + "xServ", "CONSULTAR"),
            new XElement(ns + "chNFe", chave)).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Pedido de inutilização de faixa de numeração (inutNFe 4.00); o Id segue "ID" + UF + ano + CNPJ + modelo + série + faixa.</summary>
    public static (string Id, string XmlInutilizacao) GerarInutilizacao(
        int codigoUf, int ambiente, int ano, string cnpjEmitente, int serie, long numeroInicial, long numeroFinal, string justificativa)
    {
        var cnpj = Dig(cnpjEmitente);
        if (cnpj.Length != 14) throw new ArgumentException("CNPJ do emitente inválido.");
        if (serie is < 0 or > 999) throw new ArgumentException("Série inválida.");
        if (numeroInicial < 1 || numeroFinal < numeroInicial || numeroFinal > 999_999_999)
            throw new ArgumentException("Faixa de numeração inválida.");
        var just = Txt(justificativa, "", 255);
        if (just.Length < 15) throw new ArgumentException("A justificativa da inutilização deve ter pelo menos 15 caracteres.");

        XNamespace ns = Ns;
        var ano2 = (ano % 100).ToString("00", CultureInfo.InvariantCulture);
        var id = $"ID{codigoUf:00}{ano2}{cnpj}{ModeloNfe}{serie:000}{numeroInicial:000000000}{numeroFinal:000000000}";
        var xml = new XElement(ns + "inutNFe", new XAttribute("versao", "4.00"),
            new XElement(ns + "infInut", new XAttribute("Id", id),
                new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "xServ", "INUTILIZAR"),
                new XElement(ns + "cUF", codigoUf.ToString("00", CultureInfo.InvariantCulture)),
                new XElement(ns + "ano", ano2),
                new XElement(ns + "CNPJ", cnpj),
                new XElement(ns + "mod", ModeloNfe),
                new XElement(ns + "serie", serie.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "nNFIni", numeroInicial.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "nNFFin", numeroFinal.ToString(CultureInfo.InvariantCulture)),
                new XElement(ns + "xJust", just)));
        return (id, xml.ToString(SaveOptions.DisableFormatting));
    }

    public static RespostaConsultaNfe LerRetornoConsulta(string xmlSoap)
    {
        var raiz = XDocument.Parse(xmlSoap);
        var ret = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "retConsSitNFe")
                  ?? throw new ErroComunicacaoSefaz("Resposta da SEFAZ sem retConsSitNFe.");
        var infProt = ret.Descendants().FirstOrDefault(e => e.Name.LocalName == "infProt");
        var nProt = TextoEl(infProt, "nProt");
        return new RespostaConsultaNfe(NumEl(ret, "cStat"), TextoEl(ret, "xMotivo"), string.IsNullOrEmpty(nProt) ? null : nProt, xmlSoap);
    }

    public static RespostaInutilizacaoNfe LerRetornoInutilizacao(string xmlSoap)
    {
        var raiz = XDocument.Parse(xmlSoap);
        var ret = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "retInutNFe")
                  ?? throw new ErroComunicacaoSefaz("Resposta da SEFAZ sem retInutNFe.");
        var inf = ret.Descendants().FirstOrDefault(e => e.Name.LocalName == "infInut");
        var nProt = TextoEl(inf, "nProt");
        return new RespostaInutilizacaoNfe(NumEl(inf, "cStat"), TextoEl(inf, "xMotivo"), string.IsNullOrEmpty(nProt) ? null : nProt, xmlSoap);
    }

    public static string MontarEnvEvento(string idLote, string xmlEventoAssinado)
    {
        var lote = (Dig(idLote) is { Length: > 0 } l ? l : "1");
        if (lote.Length > 15) lote = lote[..15];
        XNamespace ns = Ns;
        var env = new XElement(ns + "envEvento",
            new XAttribute("versao", "1.00"),
            new XElement(ns + "idLote", lote),
            XElement.Parse(xmlEventoAssinado));
        return env.ToString(SaveOptions.DisableFormatting);
    }

    public static string Assinar(string xml, string tagReferencia, X509Certificate2 certificado)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);
        var alvos = doc.GetElementsByTagName(tagReferencia);
        if (alvos.Count == 0 || alvos[0] is not XmlElement alvo)
            throw new InvalidOperationException($"Tag <{tagReferencia}> não encontrada para assinatura.");
        var id = alvo.GetAttribute("Id");
        if (string.IsNullOrEmpty(id))
            throw new InvalidOperationException($"Atributo Id ausente em <{tagReferencia}>.");

        using var chave = certificado.GetRSAPrivateKey() ?? throw new InvalidOperationException("O certificado digital não possui chave privada RSA.");
        var assinado = new SignedXml(doc) { SigningKey = chave };
        assinado.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        assinado.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA1Url;
        var referencia = new Reference("#" + id) { DigestMethod = SignedXml.XmlDsigSHA1Url };
        referencia.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        referencia.AddTransform(new XmlDsigC14NTransform());
        assinado.AddReference(referencia);
        var info = new KeyInfo();
        info.AddClause(new KeyInfoX509Data(certificado));
        assinado.KeyInfo = info;
        assinado.ComputeSignature();
        doc.DocumentElement!.AppendChild(doc.ImportNode(assinado.GetXml(), true));
        return doc.DocumentElement.OuterXml;
    }

    public static bool VerificarAssinatura(string xmlAssinado)
    {
        try
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml(xmlAssinado);
            var sigs = doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
            if (sigs.Count != 1 || sigs[0] is not XmlElement sig) return false;
            var s = new SignedXml(doc);
            s.LoadXml(sig);
            return s.CheckSignature();
        }
        catch (Exception) { return false; }
    }

    public static string CompactarBase64Gzip(string xml)
    {
        using var saida = new MemoryStream();
        using (var gzip = new GZipStream(saida, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(xml);
        return Convert.ToBase64String(saida.ToArray());
    }

    private static string TextoEl(XElement? e, string nome)
        => e?.Elements().FirstOrDefault(x => x.Name.LocalName == nome)?.Value ?? "";

    private static int NumEl(XElement? e, string nome)
        => int.TryParse(TextoEl(e, nome), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    public static RespostaAutorizacaoNfe LerRetornoAutorizacao(string xmlSoap)
    {
        var raiz = XDocument.Parse(xmlSoap);
        var ret = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "retEnviNFe")
                  ?? throw new ErroComunicacaoSefaz("Resposta da SEFAZ sem retEnviNFe.");
        var prot = ret.Descendants().FirstOrDefault(e => e.Name.LocalName == "protNFe");
        var infProt = prot?.Descendants().FirstOrDefault(e => e.Name.LocalName == "infProt");
        var cStat = infProt is not null ? NumEl(infProt, "cStat") : NumEl(ret, "cStat");
        var xMotivo = infProt is not null ? TextoEl(infProt, "xMotivo") : TextoEl(ret, "xMotivo");
        var nProt = TextoEl(infProt, "nProt");
        var ch = TextoEl(infProt, "chNFe");
        DateTimeOffset? dh = DateTimeOffset.TryParse(TextoEl(infProt, "dhRecbto"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto : null;
        return new RespostaAutorizacaoNfe(cStat, xMotivo, string.IsNullOrEmpty(nProt) ? null : nProt,
                                          string.IsNullOrEmpty(ch) ? null : ch, dh,
                                          prot?.ToString(SaveOptions.DisableFormatting), xmlSoap);
    }

    public static RespostaEventoNfe LerRetornoEvento(string xmlSoap)
    {
        var raiz = XDocument.Parse(xmlSoap);
        var ret = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "retEnvEvento")
                  ?? throw new ErroComunicacaoSefaz("Resposta da SEFAZ sem retEnvEvento.");
        var retEvento = ret.Descendants().FirstOrDefault(e => e.Name.LocalName == "retEvento");
        var inf = retEvento?.Descendants().FirstOrDefault(e => e.Name.LocalName == "infEvento");
        var cStat = inf is not null ? NumEl(inf, "cStat") : NumEl(ret, "cStat");
        var xMotivo = inf is not null ? TextoEl(inf, "xMotivo") : TextoEl(ret, "xMotivo");
        var nProt = TextoEl(inf, "nProt");
        return new RespostaEventoNfe(cStat, xMotivo, string.IsNullOrEmpty(nProt) ? null : nProt,
                                     retEvento?.ToString(SaveOptions.DisableFormatting), xmlSoap);
    }
}

public interface IClienteNfeSefaz
{
    Task<RespostaAutorizacaoNfe> AutorizarAsync(string uf, int ambiente, int tipoEmissao, string xmlEnviNfe, CancellationToken ct = default);
    Task<RespostaEventoNfe> EnviarEventoAsync(string uf, int ambiente, int tipoEmissao, string xmlEnvEvento, CancellationToken ct = default);
    Task<RespostaConsultaNfe> ConsultarSituacaoAsync(string uf, int ambiente, int tipoEmissao, string xmlConsSit, CancellationToken ct = default);
    Task<RespostaInutilizacaoNfe> InutilizarAsync(string uf, int ambiente, string xmlInutilizacaoAssinado, CancellationToken ct = default);
}

/// <summary>Cliente SOAP 1.2 (TLS mútuo com certificado ICP-Brasil) para autorização síncrona e eventos da NF-e 4.00 na SEFAZ.</summary>
public sealed class ClienteNfeSefaz(HttpClient http, bool ownsHttp = false) : IClienteNfeSefaz, IDisposable
{
    private const string NsWsdlAut = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeAutorizacao4";
    private const string NsWsdlEvt = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeRecepcaoEvento4";

    public static ClienteNfeSefaz Criar(X509Certificate2 certificado)
    {
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = [certificado];
        return new ClienteNfeSefaz(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) }, ownsHttp: true);
    }

    public async Task<RespostaAutorizacaoNfe> AutorizarAsync(string uf, int ambiente, int tipoEmissao, string xmlEnviNfe, CancellationToken ct = default)
    {
        var url = EndpointsNfeSefaz.UrlAutorizacao(uf, ambiente, tipoEmissao);
        var corpo = new XElement(XName.Get("nfeDadosMsg", NsWsdlAut), XElement.Parse(xmlEnviNfe));
        var ret = await PostarAsync(url, NsWsdlAut + "/nfeAutorizacaoLote", corpo, ct);
        return GeradorNfeSefaz.LerRetornoAutorizacao(ret);
    }

    public async Task<RespostaEventoNfe> EnviarEventoAsync(string uf, int ambiente, int tipoEmissao, string xmlEnvEvento, CancellationToken ct = default)
    {
        var url = EndpointsNfeSefaz.UrlEvento(uf, ambiente, tipoEmissao);
        var corpo = new XElement(XName.Get("nfeDadosMsg", NsWsdlEvt), XElement.Parse(xmlEnvEvento));
        var ret = await PostarAsync(url, NsWsdlEvt + "/nfeRecepcaoEvento", corpo, ct);
        return GeradorNfeSefaz.LerRetornoEvento(ret);
    }

    public async Task<RespostaConsultaNfe> ConsultarSituacaoAsync(string uf, int ambiente, int tipoEmissao, string xmlConsSit, CancellationToken ct = default)
    {
        const string ns = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeConsultaProtocolo4";
        var url = EndpointsNfeSefaz.UrlServico(uf, ambiente, tipoEmissao, EndpointsNfeSefaz.ServicoConsulta);
        var ret = await PostarAsync(url, ns + "/nfeConsultaNF", new XElement(XName.Get("nfeDadosMsg", ns), XElement.Parse(xmlConsSit)), ct);
        return GeradorNfeSefaz.LerRetornoConsulta(ret);
    }

    public async Task<RespostaInutilizacaoNfe> InutilizarAsync(string uf, int ambiente, string xmlInutilizacaoAssinado, CancellationToken ct = default)
    {
        const string ns = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeInutilizacao4";
        var url = EndpointsNfeSefaz.UrlServico(uf, ambiente, EndpointsNfeSefaz.EmissaoNormal, EndpointsNfeSefaz.ServicoInutilizacao);
        var ret = await PostarAsync(url, ns + "/nfeInutilizacaoNF", new XElement(XName.Get("nfeDadosMsg", ns), XElement.Parse(xmlInutilizacaoAssinado)), ct);
        return GeradorNfeSefaz.LerRetornoInutilizacao(ret);
    }

    private async Task<string> PostarAsync(Uri url, string acao, XElement corpo, CancellationToken ct)
    {
        XNamespace soap = "http://www.w3.org/2003/05/soap-envelope";
        var envelope = new XElement(soap + "Envelope", new XAttribute(XNamespace.Xmlns + "soap12", soap), new XElement(soap + "Body", corpo));
        using var conteudo = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8);
        conteudo.Headers.ContentType = MediaTypeHeaderValue.Parse($"application/soap+xml; charset=utf-8; action=\"{acao}\"");
        try
        {
            using var r = await http.PostAsync(url, conteudo, ct);
            var texto = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode && !texto.Contains("Envelope", StringComparison.Ordinal))
                throw new ErroComunicacaoSefaz($"A SEFAZ ({url.Host}) respondeu HTTP {(int)r.StatusCode} ({r.ReasonPhrase}).");
            return texto;
        }
        catch (HttpRequestException ex) { throw new ErroComunicacaoSefaz($"Sem comunicação com a SEFAZ ({url.Host}): {ex.Message}", ex); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new ErroComunicacaoSefaz($"A SEFAZ ({url.Host}) não respondeu a tempo.", ex); }
    }

    public void Dispose()
    {
        if (ownsHttp) http.Dispose();
    }
}
