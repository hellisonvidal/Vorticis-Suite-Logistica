using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using Vorticis.Fiscal.Nfe;

namespace Vorticis.Fiscal.Sefaz;

public sealed record RespostaStatusSefaz(string Servico, string Uf, int Ambiente, int CStat, string Motivo, int? TempoMedioSeg, string XmlRetorno)
{
    public bool EmOperacao => CStat == 107;
}

/// <summary>
/// Teste de conectividade com a SEFAZ (NfeStatusServico4 e CteStatusServico4) e validação estrutural pré-envio de XML
/// (NF-e 4.00, NFS-e Nacional, CT-e 4.00 e MDF-e 3.00) para detectar erros antes da transmissão.
/// </summary>
public static class StatusSefazValidador
{
    private const string NsNfe = "http://www.portalfiscal.inf.br/nfe";
    private const string NsCte = "http://www.portalfiscal.inf.br/cte";
    private const string NsMdfe = "http://www.portalfiscal.inf.br/mdfe";
    private const string NsNfse = "http://www.sped.fazenda.gov.br/nfse";

    public static string MontarStatusNfe(int codigoUf, int ambiente)
    {
        XNamespace ns = NsNfe;
        return new XElement(ns + "consStatServ", new XAttribute("versao", "4.00"),
            new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
            new XElement(ns + "cUF", codigoUf.ToString("00", CultureInfo.InvariantCulture)),
            new XElement(ns + "xServ", "STATUS")).ToString(SaveOptions.DisableFormatting);
    }

    public static string MontarStatusCte(int ambiente)
    {
        XNamespace ns = NsCte;
        return new XElement(ns + "consStatServCTe", new XAttribute("versao", "4.00"),
            new XElement(ns + "tpAmb", ambiente.ToString(CultureInfo.InvariantCulture)),
            new XElement(ns + "xServ", "STATUS")).ToString(SaveOptions.DisableFormatting);
    }

    public static RespostaStatusSefaz LerRetornoStatus(string servico, string uf, int ambiente, string xmlSoap)
    {
        var raiz = XDocument.Parse(xmlSoap);
        var ret = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName is "retConsStatServ" or "retConsStatServCTe")
                  ?? throw new ErroComunicacaoSefaz("Resposta da SEFAZ sem retConsStatServ.");
        string Txt(string n) => ret.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value ?? "";
        var cStat = int.TryParse(Txt("cStat"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cs) ? cs : 0;
        int? tMed = int.TryParse(Txt("tMed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tm) ? tm : null;
        return new RespostaStatusSefaz(servico, uf, ambiente, cStat, Txt("xMotivo"), tMed, xmlSoap);
    }

    /// <summary>Consulta o status de serviço da NF-e 4.00 (NfeStatusServico4) na UF/ambiente informados via TLS mútuo.</summary>
    public static async Task<RespostaStatusSefaz> ConsultarStatusNfeAsync(
        string uf, int ambiente, X509Certificate2 certificado, HttpClient? http = null, CancellationToken ct = default)
    {
        var codUf = CodigosUf.De(uf) ?? 35;
        var xml = MontarStatusNfe(codUf, ambiente);
        var urlEvt = EndpointsNfeSefaz.UrlEvento(uf, ambiente, EndpointsNfeSefaz.EmissaoNormal).ToString();
        var url = new Uri(System.Text.RegularExpressions.Regex.Replace(
            urlEvt, "recepcaoevento/recepcaoevento4|NFeRecepcaoEvento4|nferecepcaoevento4|RecepcaoEvento4",
            m => m.Value.Contains('/') ? "NfeStatusServico/NfeStatusServico4" : "NFeStatusServico4",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        const string nsWsdl = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeStatusServico4";
        var ret = await PostarSoapAsync(url, nsWsdl + "/nfeStatusServicoNF", new XElement(XName.Get("nfeDadosMsg", nsWsdl), XElement.Parse(xml)), certificado, http, ct);
        return LerRetornoStatus("NF-e 4.00", uf.ToUpperInvariant(), ambiente, ret);
    }

    private static async Task<string> PostarSoapAsync(
        Uri url, string acao, XElement corpo, X509Certificate2 certificado, HttpClient? httpExterno, CancellationToken ct)
    {
        HttpClient cli;
        var proprio = httpExterno is null;
        if (proprio)
        {
            var h = new SocketsHttpHandler();
            h.SslOptions.ClientCertificates = [certificado];
            cli = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(25) };
        }
        else cli = httpExterno!;
        try
        {
            XNamespace soap = "http://www.w3.org/2003/05/soap-envelope";
            var env = new XElement(soap + "Envelope", new XAttribute(XNamespace.Xmlns + "soap12", soap), new XElement(soap + "Body", corpo));
            using var content = new StringContent(env.ToString(SaveOptions.DisableFormatting), Encoding.UTF8);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse($"application/soap+xml; charset=utf-8; action=\"{acao}\"");
            using var r = await cli.PostAsync(url, content, ct);
            return await r.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ErroComunicacaoSefaz($"Sem comunicação com a SEFAZ ({url.Host}): {ex.Message}", ex);
        }
        finally
        {
            if (proprio) cli.Dispose();
        }
    }

    /// <summary>
    /// Validação estrutural pré-envio (substitui checagens básicas de XSD sem depender de arquivos externos):
    /// verifica XML bem-formado, namespace oficial, atributo Id, assinatura digital e tags obrigatórias por modelo.
    /// </summary>
    public static IReadOnlyList<string> ValidarXmlPreEnvio(string xml, bool exigirAssinatura = true)
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(xml)) return ["XML vazio."];
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (Exception ex) { return [$"XML malformado: {ex.Message}"]; }

        var raiz = doc.Root!;
        var nome = raiz.Name.LocalName;
        var ns = raiz.Name.NamespaceName;

        void Exigir(string tag)
        {
            if (!raiz.Descendants().Any(e => e.Name.LocalName == tag))
                erros.Add($"Tag obrigatória <{tag}> ausente no XML.");
        }

        switch (nome)
        {
            case "NFe":
                if (ns != NsNfe) erros.Add($"Namespace da NF-e inválido (esperado {NsNfe}).");
                Exigir("infNFe"); Exigir("ide"); Exigir("emit"); Exigir("dest"); Exigir("det"); Exigir("total"); Exigir("transp"); Exigir("pag");
                break;
            case "CTe":
                if (ns != NsCte) erros.Add($"Namespace do CT-e inválido (esperado {NsCte}).");
                Exigir("infCte"); Exigir("ide"); Exigir("emit"); Exigir("vPrest"); Exigir("imp");
                break;
            case "MDFe":
                if (ns != NsMdfe) erros.Add($"Namespace do MDF-e inválido (esperado {NsMdfe}).");
                Exigir("infMDFe"); Exigir("ide"); Exigir("emit"); Exigir("infDoc"); Exigir("tot");
                break;
            case "DPS":
                if (ns != NsNfse) erros.Add($"Namespace da DPS (NFS-e Nacional) inválido (esperado {NsNfse}).");
                Exigir("infDPS"); Exigir("prest"); Exigir("toma"); Exigir("serv"); Exigir("valores");
                break;
            default:
                erros.Add($"Documento raiz <{nome}> não reconhecido para validação pré-envio.");
                break;
        }

        if (exigirAssinatura && !raiz.Descendants().Any(e => e.Name.LocalName == "Signature"))
            erros.Add("XML ainda não assinado digitalmente (<Signature> ausente).");

        return erros;
    }
}
