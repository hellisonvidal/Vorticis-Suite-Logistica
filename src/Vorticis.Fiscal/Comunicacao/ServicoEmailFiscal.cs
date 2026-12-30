using System.Net;
using System.Net.Mail;
using Npgsql;
using Vorticis.Application.Seguranca;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Postgres;

namespace Vorticis.Fiscal.Comunicacao;

public sealed record ConfiguracaoEmailSmtp(
    string ServidorSmtp = "",
    int Porta = 587,
    bool UsarSsl = true,
    string? UsuarioSmtp = null,
    string? SenhaSmtp = null,
    string RemetenteEmail = "",
    string RemetenteNome = "",
    bool EnviarAutomaticoNfe = false,
    bool EnviarAutomaticoCte = false);

public sealed record AnexoEmail(string NomeArquivo, byte[] Conteudo, string TipoMime);

public interface ITransporteEmail
{
    Task EnviarAsync(ConfiguracaoEmailSmtp cfg, string destinatario, string assunto, string corpo, IReadOnlyList<AnexoEmail> anexos, CancellationToken ct = default);
}

public sealed class TransporteEmailSmtp : ITransporteEmail
{
    public async Task EnviarAsync(ConfiguracaoEmailSmtp cfg, string destinatario, string assunto, string corpo, IReadOnlyList<AnexoEmail> anexos, CancellationToken ct = default)
    {
        using var msg = new MailMessage
        {
            From = new MailAddress(cfg.RemetenteEmail, cfg.RemetenteNome),
            Subject = assunto,
            Body = corpo,
            IsBodyHtml = false,
        };
        msg.To.Add(destinatario);
        var streams = new List<MemoryStream>();
        try
        {
            foreach (var a in anexos)
            {
                var ms = new MemoryStream(a.Conteudo);
                streams.Add(ms);
                msg.Attachments.Add(new Attachment(ms, a.NomeArquivo, a.TipoMime));
            }
            using var cli = new SmtpClient(cfg.ServidorSmtp, cfg.Porta)
            {
                EnableSsl = cfg.UsarSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 20_000,
            };
            if (!string.IsNullOrWhiteSpace(cfg.UsuarioSmtp))
                cli.Credentials = new NetworkCredential(cfg.UsuarioSmtp, cfg.SenhaSmtp ?? "");
            await cli.SendMailAsync(msg, ct);
        }
        finally
        {
            foreach (var s in streams) s.Dispose();
        }
    }
}

/// <summary>Configuração SMTP por empresa e envio de documentos fiscais (DANFE/DANFSE/DACTE + XML) por e-mail com histórico de envios.</summary>
public sealed class ServicoEmailFiscal(NpgsqlDataSource ds, Autorizador autorizador)
{
    public async Task<Resultado<ConfiguracaoEmailSmtp>> ConfiguracaoAsync(long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ConfiguracaoEmailSmtp>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } n) return n;
        await using var cmd = ds.CreateCommand("""
            SELECT servidor_smtp, porta, usar_ssl, usuario_smtp, senha_smtp, remetente_email, remetente_nome, enviar_automatico_nfe, enviar_automatico_cte
              FROM core.email_configuracao WHERE empresa_id = @e
            """).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? Resultado<ConfiguracaoEmailSmtp>.Ok(new ConfiguracaoEmailSmtp(
                r.GetString(0), r.GetInt32(1), r.GetBoolean(2), r.Texto(3), r.Texto(4), r.GetString(5), r.GetString(6), r.GetBoolean(7), r.GetBoolean(8)))
            : Resultado<ConfiguracaoEmailSmtp>.Ok(new ConfiguracaoEmailSmtp());
    }

    public async Task<Resultado> GravarConfiguracaoAsync(long empresa, ConfiguracaoEmailSmtp c, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return Resultado.Falha(n.Erros);
        if (string.IsNullOrWhiteSpace(c.ServidorSmtp)) return Resultado.Falha("Informe o servidor SMTP.");
        if (c.Porta is < 1 or > 65535) return Resultado.Falha("Porta SMTP inválida.");
        if (string.IsNullOrWhiteSpace(c.RemetenteEmail) || !c.RemetenteEmail.Contains('@'))
            return Resultado.Falha("Informe um e-mail remetente válido.");

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO core.email_configuracao (empresa_id, servidor_smtp, porta, usar_ssl, usuario_smtp, senha_smtp, remetente_email, remetente_nome, enviar_automatico_nfe, enviar_automatico_cte)
                VALUES (@e, @s, @p, @ssl, @u, @pw, @re, @rn, @an, @ac)
                ON CONFLICT (empresa_id) DO UPDATE
                   SET servidor_smtp = EXCLUDED.servidor_smtp, porta = EXCLUDED.porta, usar_ssl = EXCLUDED.usar_ssl,
                       usuario_smtp = EXCLUDED.usuario_smtp, senha_smtp = COALESCE(NULLIF(EXCLUDED.senha_smtp, ''), core.email_configuracao.senha_smtp),
                       remetente_email = EXCLUDED.remetente_email, remetente_nome = EXCLUDED.remetente_nome,
                       enviar_automatico_nfe = EXCLUDED.enviar_automatico_nfe, enviar_automatico_cte = EXCLUDED.enviar_automatico_cte,
                       atualizado_em = now()
                """, con, tx)
                .Com("e", empresa).Com("s", c.ServidorSmtp.Trim()).Com("p", c.Porta).Com("ssl", c.UsarSsl)
                .ComTexto("u", string.IsNullOrWhiteSpace(c.UsuarioSmtp) ? null : c.UsuarioSmtp.Trim())
                .ComTexto("pw", string.IsNullOrWhiteSpace(c.SenhaSmtp) ? null : c.SenhaSmtp)
                .Com("re", c.RemetenteEmail.Trim())
                .Com("rn", string.IsNullOrWhiteSpace(c.RemetenteNome) ? c.RemetenteEmail.Trim() : c.RemetenteNome.Trim())
                .Com("an", c.EnviarAutomaticoNfe).Com("ac", c.EnviarAutomaticoCte);
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado.Ok();
    }

    public async Task<Resultado> EnviarDocumentoAsync(
        long empresa, string destinatario, string assunto, string corpo, string? tipoDocumento, string? chave,
        IReadOnlyList<AnexoEmail> anexos, long usuario, ITransporteEmail? transporte = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return Resultado.Falha(n.Erros);
        if (string.IsNullOrWhiteSpace(destinatario) || !destinatario.Contains('@'))
            return Resultado.Falha("Informe um e-mail destinatário válido.");
        var cfgRes = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!cfgRes.Sucesso) return Resultado.Falha(cfgRes.Erros);
        var cfg = cfgRes.Valor;
        if (string.IsNullOrWhiteSpace(cfg.ServidorSmtp) || string.IsNullOrWhiteSpace(cfg.RemetenteEmail))
            return Resultado.Falha("Configure o servidor SMTP da empresa antes de enviar e-mails.");

        var txEmail = transporte ?? new TransporteEmailSmtp();
        try
        {
            await txEmail.EnviarAsync(cfg, destinatario.Trim(), assunto.Trim(), corpo, anexos, ct);
            await RegistrarEnvioAsync(empresa, destinatario.Trim(), assunto.Trim(), tipoDocumento, chave, true, "Enviado", usuario, ct);
            return Resultado.Ok();
        }
        catch (Exception ex)
        {
            await RegistrarEnvioAsync(empresa, destinatario.Trim(), assunto.Trim(), tipoDocumento, chave, false, ex.Message, usuario, ct);
            return Resultado.Falha($"Não foi possível enviar o e-mail: {ex.Message}");
        }
    }

    private async Task RegistrarEnvioAsync(long empresa, string dest, string assunto, string? tipo, string? chave, bool ok, string msg, long usuario, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("""
            INSERT INTO core.email_envio (empresa_id, destinatario, assunto, tipo_documento, chave, sucesso, mensagem, enviado_por)
            VALUES (@e, @d, @a, @t, @c, @ok, @m, @u)
            """).Com("e", empresa).Com("d", dest).Com("a", assunto).ComTexto("t", tipo).ComTexto("c", chave)
            .Com("ok", ok).ComTexto("m", msg.Length > 500 ? msg[..500] : msg).Com("u", usuario);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
