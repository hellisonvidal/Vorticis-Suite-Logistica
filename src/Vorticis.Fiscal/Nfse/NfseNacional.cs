using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Nfse;

/// <summary>Prestador (a própria empresa) da DPS. <paramref name="OptanteSimples"/>: 1 não optante, 2 MEI, 3 ME/EPP; <paramref name="RegimeEspecial"/>: 0 nenhum.</summary>
public sealed record PrestadorDps(string Cnpj, string? InscricaoMunicipal, int OptanteSimples, int RegimeEspecial = 0);

/// <summary>Tomador do serviço; CPF ou CNPJ (só dígitos). Endereço nacional opcional.</summary>
public sealed record TomadorDps(string Documento, string Nome, string? CodigoMunicipio = null, string? Cep = null, string? Logradouro = null,
                                string? Numero = null, string? Bairro = null, string? Email = null);

/// <summary>Dados para montar a DPS (Declaração de Prestação de Serviço) do leiaute nacional 1.00.</summary>
/// <param name="CodigoTributacaoNacional">cTribNac: 6 dígitos (item/subitem/desdobro da LC 116).</param>
/// <param name="TributacaoIssqn">1 tributável, 2 imunidade, 3 exportação, 4 não incidência.</param>
/// <param name="RetencaoIssqn">1 não retido, 2 retido pelo tomador, 3 retido pelo intermediário.</param>
/// <param name="AliquotaIss">Alíquota do ISS em % (somente fora do Simples Nacional).</param>
public sealed record DadosDps(
    int Ambiente, string CodigoMunicipioEmissor, int Serie, long Numero, DateTimeOffset Emissao, DateOnly Competencia,
    PrestadorDps Prestador, TomadorDps Tomador, string CodigoMunicipioPrestacao, string CodigoTributacaoNacional, string Descricao,
    decimal ValorServico, int TributacaoIssqn = 1, int RetencaoIssqn = 1, decimal AliquotaIss = 0, string VersaoAplicativo = "Vorticis 0.5",
    TributosIbsCbsFiscal? IbsCbs = null);

/// <summary>Resultado da autorização (POST /nfse). Em rejeição, <see cref="Sucesso"/> é falso e <see cref="Erros"/> traz código e descrição.</summary>
public sealed record RespostaNfse(bool Sucesso, string? ChaveAcesso, string? XmlNfse, string? IdDps, IReadOnlyList<string> Erros, string Json);

/// <summary>Resultado de um evento (cancelamento 101101).</summary>
public sealed record RespostaEventoNfse(bool Sucesso, string? XmlEvento, IReadOnlyList<string> Erros, string Json);

public static class EndpointsNfseNacional
{
    public static Uri BaseSefin(int ambiente) => new(ambiente == 1
        ? "https://sefin.nfse.gov.br/SefinNacional/"
        : "https://sefin.producaorestrita.nfse.gov.br/SefinNacional/");

    public static Uri Emissao(int ambiente) => new(BaseSefin(ambiente), "nfse");

    public static Uri Eventos(int ambiente, string chave) => new(BaseSefin(ambiente), $"nfse/{chave}/eventos");
}

/// <summary>Geração e assinatura da DPS e do pedido de cancelamento da NFS-e nacional (leiaute 1.00), e leitura das respostas da Sefin Nacional.</summary>
public static class GeradorNfseNacional
{
    public const string Ns = "http://www.sped.fazenda.gov.br/nfse";
    public const string VersaoLeiaute = "1.00";

    private static string Dig(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    private static string Txt(string? s, int max)
    {
        var t = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length > max ? t[..max] : t;
    }

    private static string Dec(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Id da infDPS: "DPS" + município (7) + tipo de inscrição (1 CPF, 2 CNPJ) + inscrição (14) + série (5) + número (15) = 45 caracteres.</summary>
    public static string IdDps(string codigoMunicipio, string cnpjPrestador, int serie, long numero)
        => $"DPS{Dig(codigoMunicipio):D7}2{Dig(cnpjPrestador).PadLeft(14, '0')}{serie.ToString("D5", CultureInfo.InvariantCulture)}{numero.ToString("D15", CultureInfo.InvariantCulture)}";

    /// <summary>Valida os dados antes de gerar o XML; devolve as mensagens (em português) de tudo que impede a emissão.</summary>
    public static IReadOnlyList<string> Validar(DadosDps d)
    {
        var e = new List<string>();
        if (d.Ambiente is not (1 or 2)) e.Add("Ambiente inválido (1 = produção, 2 = produção restrita).");
        if (Dig(d.CodigoMunicipioEmissor).Length != 7) e.Add("Código IBGE do município emissor deve ter 7 dígitos.");
        if (Dig(d.CodigoMunicipioPrestacao).Length != 7) e.Add("Código IBGE do município da prestação deve ter 7 dígitos.");
        if (d.Serie is < 1 or > 99999) e.Add("Série da DPS deve estar entre 1 e 99999.");
        if (d.Numero is < 1 or > 999_999_999_999_999) e.Add("Número da DPS inválido.");
        if (Dig(d.Prestador.Cnpj).Length != 14 || !Vorticis.Domain.Cadastros.Cnpj.Valido(Dig(d.Prestador.Cnpj))) e.Add("CNPJ do prestador inválido.");
        if (d.Prestador.OptanteSimples is < 1 or > 3) e.Add("Informe se o prestador é optante do Simples Nacional (1 não, 2 MEI, 3 ME/EPP).");
        var doc = Dig(d.Tomador.Documento);
        if (doc.Length is not (11 or 14)) e.Add("CPF/CNPJ do tomador inválido.");
        else if (doc.Length == 14 && !Vorticis.Domain.Cadastros.Cnpj.Valido(doc)) e.Add("CNPJ do tomador inválido.");
        if (string.IsNullOrWhiteSpace(d.Tomador.Nome)) e.Add("Nome do tomador é obrigatório.");
        if (Dig(d.CodigoTributacaoNacional).Length != 6) e.Add("Código de tributação nacional deve ter 6 dígitos (ex.: 070101).");
        if (string.IsNullOrWhiteSpace(d.Descricao)) e.Add("Descrição do serviço é obrigatória.");
        if (d.ValorServico <= 0) e.Add("Valor do serviço deve ser maior que zero.");
        if (d.TributacaoIssqn is < 1 or > 4) e.Add("Tributação do ISSQN inválida.");
        if (d.RetencaoIssqn is < 1 or > 3) e.Add("Retenção do ISSQN inválida.");
        if (d.AliquotaIss is < 0 or > 5) e.Add("Alíquota de ISS deve estar entre 0% e 5%.");
        if (d.Prestador.OptanteSimples == 1 && d.TributacaoIssqn == 1 && d.AliquotaIss <= 0)
            e.Add("Prestador fora do Simples Nacional: informe a alíquota do ISS.");
        return e;
    }

    /// <summary>Monta a DPS (sem assinatura). O prestador é sempre o emitente (tpEmit = 1).</summary>
    public static (string Id, string Xml) GerarDps(DadosDps d)
    {
        var erros = Validar(d);
        if (erros.Count > 0) throw new ArgumentException(string.Join(" ", erros));

        XNamespace ns = Ns;
        var id = IdDps(d.CodigoMunicipioEmissor, d.Prestador.Cnpj, d.Serie, d.Numero);
        var simples = d.Prestador.OptanteSimples != 1;

        var prest = new XElement(ns + "prest", new XElement(ns + "CNPJ", Dig(d.Prestador.Cnpj)));
        if (!string.IsNullOrWhiteSpace(d.Prestador.InscricaoMunicipal)) prest.Add(new XElement(ns + "IM", Txt(Dig(d.Prestador.InscricaoMunicipal), 15)));
        prest.Add(new XElement(ns + "regTrib",
            new XElement(ns + "opSimpNac", d.Prestador.OptanteSimples),
            new XElement(ns + "regEspTrib", d.Prestador.RegimeEspecial)));

        var doc = Dig(d.Tomador.Documento);
        var toma = new XElement(ns + "toma", new XElement(ns + (doc.Length == 11 ? "CPF" : "CNPJ"), doc), new XElement(ns + "xNome", Txt(d.Tomador.Nome, 150)));
        if (Dig(d.Tomador.CodigoMunicipio).Length == 7 && Dig(d.Tomador.Cep).Length == 8 && !string.IsNullOrWhiteSpace(d.Tomador.Logradouro))
            toma.Add(new XElement(ns + "end",
                new XElement(ns + "endNac", new XElement(ns + "cMun", Dig(d.Tomador.CodigoMunicipio)), new XElement(ns + "CEP", Dig(d.Tomador.Cep))),
                new XElement(ns + "xLgr", Txt(d.Tomador.Logradouro, 255)),
                new XElement(ns + "nro", Txt(string.IsNullOrWhiteSpace(d.Tomador.Numero) ? "S/N" : d.Tomador.Numero, 60)),
                new XElement(ns + "xBairro", Txt(string.IsNullOrWhiteSpace(d.Tomador.Bairro) ? "Centro" : d.Tomador.Bairro, 60))));
        if (!string.IsNullOrWhiteSpace(d.Tomador.Email)) toma.Add(new XElement(ns + "email", Txt(d.Tomador.Email, 80)));

        var tribMun = new XElement(ns + "tribMun", new XElement(ns + "tribISSQN", d.TributacaoIssqn));
        if (d.TributacaoIssqn == 1 && !simples) tribMun.Add(new XElement(ns + "pAliq", Dec(d.AliquotaIss)));
        tribMun.Add(new XElement(ns + "tpRetISSQN", d.RetencaoIssqn));

        var trib = new XElement(ns + "trib", tribMun);
        if (simples) trib.Add(new XElement(ns + "totTrib", new XElement(ns + "indTotTrib", 0)));
        if (d.IbsCbs is { } ibs) trib.Add(CalculadoraIbsCbsFiscal.ElementoXml(ns, ibs));

        var infDps = new XElement(ns + "infDPS", new XAttribute("Id", id),
            new XElement(ns + "tpAmb", d.Ambiente),
            new XElement(ns + "dhEmi", d.Emissao.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)),
            new XElement(ns + "verAplic", Txt(d.VersaoAplicativo, 20)),
            new XElement(ns + "serie", d.Serie),
            new XElement(ns + "nDPS", d.Numero),
            new XElement(ns + "dCompet", d.Competencia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(ns + "tpEmit", 1),
            new XElement(ns + "cLocEmi", Dig(d.CodigoMunicipioEmissor)),
            prest, toma,
            new XElement(ns + "serv",
                new XElement(ns + "locPrest", new XElement(ns + "cLocPrestacao", Dig(d.CodigoMunicipioPrestacao))),
                new XElement(ns + "cServ", new XElement(ns + "cTribNac", Dig(d.CodigoTributacaoNacional)), new XElement(ns + "xDescServ", Txt(d.Descricao, 2000)))),
            new XElement(ns + "valores", new XElement(ns + "vServPrest", new XElement(ns + "vServ", Dec(d.ValorServico))), trib));

        var xml = new XElement(ns + "DPS", new XAttribute("versao", VersaoLeiaute), infDps);
        return (id, xml.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>
    /// Pedido de registro do evento de cancelamento (101101). Motivo: 1 erro na emissão, 2 serviço não prestado, 9 outros.
    /// Id: "PRE" + chave (50) + tipo do evento (6); o sequencial (nPedRegEvento) tem 3 dígitos.
    /// </summary>
    public static (string Id, string Xml) GerarPedidoCancelamento(int ambiente, string cnpjAutor, string chaveNfse, int motivo, string justificativa, DateTimeOffset dataHora,
                                                                   string versaoAplicativo = "Vorticis 0.5")
    {
        var chave = Dig(chaveNfse);
        if (chave.Length != 50) throw new ArgumentException("A chave de acesso da NFS-e deve ter 50 dígitos.");
        if (motivo is not (1 or 2 or 9)) throw new ArgumentException("Motivo do cancelamento inválido (1, 2 ou 9).");
        var just = Txt(justificativa, 255);
        if (just.Length < 15) throw new ArgumentException("A justificativa do cancelamento deve ter pelo menos 15 caracteres.");
        if (Dig(cnpjAutor).Length != 14) throw new ArgumentException("CNPJ do autor do evento inválido.");

        XNamespace ns = Ns;
        var id = $"PRE{chave}101101";
        var xml = new XElement(ns + "pedRegEvento", new XAttribute("versao", VersaoLeiaute),
            new XElement(ns + "infPedReg", new XAttribute("Id", id),
                new XElement(ns + "tpAmb", ambiente),
                new XElement(ns + "verAplic", Txt(versaoAplicativo, 20)),
                new XElement(ns + "dhEvento", dataHora.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)),
                new XElement(ns + "CNPJAutor", Dig(cnpjAutor)),
                new XElement(ns + "chNFSe", chave),
                new XElement(ns + "nPedRegEvento", "001"),
                new XElement(ns + "e101101",
                    new XElement(ns + "xDesc", "Cancelamento de NFS-e"),
                    new XElement(ns + "cMotivo", motivo),
                    new XElement(ns + "xMotivo", just))));
        return (id, xml.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>Assinatura XMLDSig enveloped sobre o Id de <paramref name="tagReferencia"/> (infDPS ou infPedReg), com a assinatura como filha da raiz.</summary>
    public static string Assinar(string xml, string tagReferencia, X509Certificate2 certificado)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);
        var alvos = doc.GetElementsByTagName(tagReferencia);
        if (alvos.Count == 0 || alvos[0] is not XmlElement alvo) throw new InvalidOperationException($"Tag <{tagReferencia}> não encontrada para assinatura.");
        var id = alvo.GetAttribute("Id");
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException($"Atributo Id ausente em <{tagReferencia}>.");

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
        using (var w = new StreamWriter(gzip, new UTF8Encoding(false))) w.Write(xml);
        return Convert.ToBase64String(saida.ToArray());
    }

    public static string DescompactarBase64Gzip(string base64)
    {
        using var entrada = new MemoryStream(Convert.FromBase64String(base64.Trim()));
        using var gzip = new GZipStream(entrada, CompressionMode.Decompress);
        using var r = new StreamReader(gzip, Encoding.UTF8);
        return r.ReadToEnd();
    }

    private static IReadOnlyList<string> LerErros(JsonElement raiz)
    {
        var lista = new List<string>();
        foreach (var nome in new[] { "erros", "erro" })
        {
            if (!raiz.TryGetProperty(nome, out var erros)) continue;
            var itens = erros.ValueKind == JsonValueKind.Array ? erros.EnumerateArray().ToList() : [erros];
            foreach (var e in itens)
            {
                if (e.ValueKind != JsonValueKind.Object) { lista.Add(e.ToString()); continue; }
                var cod = e.TryGetProperty("codigo", out var c) ? c.ToString() : "";
                var desc = e.TryGetProperty("descricao", out var ds) ? ds.GetString() : null;
                var compl = e.TryGetProperty("complemento", out var cp) && cp.ValueKind == JsonValueKind.String ? cp.GetString() : null;
                lista.Add(string.Join(" – ", new[] { cod, desc, compl }.Where(s => !string.IsNullOrWhiteSpace(s))));
            }
        }
        return lista;
    }

    public static RespostaNfse LerRetornoEmissao(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new ErroComunicacaoSefaz("Resposta da NFS-e nacional não é um JSON válido: " + ex.Message, ex); }
        using (doc)
        {
            var r = doc.RootElement;
            var erros = LerErros(r);
            var xmlB64 = r.TryGetProperty("nfseXmlGZipB64", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            var chave = r.TryGetProperty("chaveAcesso", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var idDps = r.TryGetProperty("idDps", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            if (xmlB64 is null || erros.Count > 0)
                return new RespostaNfse(false, chave, null, idDps, erros.Count > 0 ? erros : ["A Sefin Nacional não devolveu a NFS-e."], json);
            var xml = DescompactarBase64Gzip(xmlB64);
            chave ??= XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "infNFSe")?.Attribute("Id")?.Value?.Replace("NFS", "");
            return new RespostaNfse(true, chave, xml, idDps, [], json);
        }
    }

    public static RespostaEventoNfse LerRetornoEvento(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new ErroComunicacaoSefaz("Resposta da NFS-e nacional não é um JSON válido: " + ex.Message, ex); }
        using (doc)
        {
            var r = doc.RootElement;
            var erros = LerErros(r);
            var b64 = r.TryGetProperty("eventoXmlGZipB64", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            if (b64 is null || erros.Count > 0)
                return new RespostaEventoNfse(false, null, erros.Count > 0 ? erros : ["A Sefin Nacional não registrou o evento."], json);
            return new RespostaEventoNfse(true, DescompactarBase64Gzip(b64), [], json);
        }
    }
}

public interface IClienteNfseNacional
{
    Task<RespostaNfse> EmitirAsync(int ambiente, string dpsAssinada, CancellationToken ct = default);
    Task<RespostaEventoNfse> CancelarAsync(int ambiente, string chave, string pedidoAssinado, CancellationToken ct = default);
}

/// <summary>Cliente REST (TLS mútuo com certificado ICP-Brasil) da Sefin Nacional da NFS-e.</summary>
public sealed class ClienteNfseNacional : IClienteNfseNacional, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public ClienteNfseNacional(HttpClient http, bool ownsHttp = false)
    {
        _http = http;
        _ownsHttp = ownsHttp;
    }

    public static ClienteNfseNacional Criar(X509Certificate2 certificado)
    {
        var handler = new SocketsHttpHandler();
        handler.SslOptions.ClientCertificates = [certificado];
        return new ClienteNfseNacional(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) }, ownsHttp: true);
    }

    public async Task<RespostaNfse> EmitirAsync(int ambiente, string dpsAssinada, CancellationToken ct = default)
    {
        var corpo = JsonSerializer.Serialize(new { dpsXmlGZipB64 = GeradorNfseNacional.CompactarBase64Gzip(dpsAssinada) });
        return GeradorNfseNacional.LerRetornoEmissao(await PostarAsync(EndpointsNfseNacional.Emissao(ambiente), corpo, ct));
    }

    public async Task<RespostaEventoNfse> CancelarAsync(int ambiente, string chave, string pedidoAssinado, CancellationToken ct = default)
    {
        var corpo = JsonSerializer.Serialize(new { pedidoRegistroEventoXmlGZipB64 = GeradorNfseNacional.CompactarBase64Gzip(pedidoAssinado) });
        return GeradorNfseNacional.LerRetornoEvento(await PostarAsync(EndpointsNfseNacional.Eventos(ambiente, chave), corpo, ct));
    }

    private async Task<string> PostarAsync(Uri url, string json, CancellationToken ct)
    {
        using var conteudo = new StringContent(json, Encoding.UTF8);
        conteudo.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        try
        {
            using var r = await _http.PostAsync(url, conteudo, ct);
            var texto = await r.Content.ReadAsStringAsync(ct);
            // rejeições de negócio vêm com HTTP 4xx e corpo JSON de erros: só falha de transporte/servidor vira exceção
            if (!r.IsSuccessStatusCode && !texto.TrimStart().StartsWith('{'))
                throw new ErroComunicacaoSefaz($"A NFS-e nacional ({url.Host}) respondeu HTTP {(int)r.StatusCode} ({r.ReasonPhrase}).");
            return texto;
        }
        catch (HttpRequestException ex) { throw new ErroComunicacaoSefaz($"Sem comunicação com a NFS-e nacional ({url.Host}): {ex.Message}", ex); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new ErroComunicacaoSefaz($"A NFS-e nacional ({url.Host}) não respondeu a tempo.", ex); }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
