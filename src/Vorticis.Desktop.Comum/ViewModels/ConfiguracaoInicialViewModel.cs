using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Npgsql;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;

namespace Vorticis.Desktop.Comum.ViewModels;

/// <summary>
/// Assistente obrigatório de configuração inicial na instalação do sistema.
/// Garante que parâmetros essenciais de empresa, contabilidade, centros de custo, frotas, fiscal
/// e estatísticas do PostgreSQL (ANALYZE) estejam configurados antes do uso operacional.
/// </summary>
public partial class ConfiguracaoInicialViewModel(MainViewModelBase main) : ModuloViewModel(main)
{
    [ObservableProperty] private bool _obrigatoria;
    [ObservableProperty] private string _empresaNome = "";
    [ObservableProperty] private string _empresaCnpj = "";
    [ObservableProperty] private string _empresaUf = "";

    // 1. Módulos ativos
    [ObservableProperty] private bool _moduloContabil = true;
    [ObservableProperty] private bool _moduloFiscal = true;
    [ObservableProperty] private bool _moduloFrota = true;
    [ObservableProperty] private bool _moduloErp = true;

    // 2. Contabilidade e centros de custo
    [ObservableProperty] private bool _usaCentroCusto = true;
    [ObservableProperty] private bool _usaParticipantes;
    [ObservableProperty] private string _mascaraPlano = "9.9.99.999";
    [ObservableProperty] private string _mascaraCentroCusto = "9.99.999";

    // 3. Frotas e logística
    [ObservableProperty] private bool _usarCentroCustoPorFrota = true;
    [ObservableProperty] private string _diasAviso = "30";
    [ObservableProperty] private string _toleranciaConsumo = "15";
    [ObservableProperty] private string _fatorRodoviario = "1,25";
    [ObservableProperty] private string _velocidadeMedia = "60";

    // 4. Fiscal e performance do banco
    [ObservableProperty] private bool _fiscalUsaCentroCusto = true;
    [ObservableProperty] private bool _otimizarBanco = true;
    [ObservableProperty] private string _resumoIntegridade = "";

    public async Task CarregarAsync()
    {
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        var g = NovaGeracao();
        Erros.Clear();
        Mensagem = null;
        try
        {
            await using var con = await app.DataSource.OpenConnectionAsync();
            await using (var cmd = new NpgsqlCommand("""
                SELECT razao_social, cnpj, uf, modulo_contabil, modulo_fiscal, modulo_frota, modulo_erp,
                       usa_centro_custo, usa_participantes, mascara_plano, mascara_centro_custo,
                       configuracao_inicial_concluida
                  FROM core.empresa WHERE id = @e
                """, con))
            {
                cmd.Parameters.AddWithValue("e", empresa);
                await using var r = await cmd.ExecuteReaderAsync();
                if (await r.ReadAsync() && EhAtual(g))
                {
                    EmpresaNome = r.GetString(0);
                    EmpresaCnpj = Domain.Cadastros.Cnpj.Formatar(r.GetString(1));
                    EmpresaUf = r.IsDBNull(2) ? "" : r.GetString(2);
                    ModuloContabil = r.GetBoolean(3);
                    ModuloFiscal = r.GetBoolean(4);
                    ModuloFrota = r.GetBoolean(5);
                    ModuloErp = r.GetBoolean(6);
                    UsaCentroCusto = r.GetBoolean(7) || !r.GetBoolean(11);
                    UsaParticipantes = r.GetBoolean(8);
                    MascaraPlano = r.IsDBNull(9) || string.IsNullOrWhiteSpace(r.GetString(9)) ? "9.9.99.999" : r.GetString(9);
                    MascaraCentroCusto = r.IsDBNull(10) || string.IsNullOrWhiteSpace(r.GetString(10)) ? "9.99.999" : r.GetString(10);
                    Obrigatoria = !r.GetBoolean(11);
                }
            }

            await using (var cmd = new NpgsqlCommand("""
                SELECT dias_aviso, tolerancia_consumo, fator_rodoviario, velocidade_media, usar_centro_custo_por_frota
                  FROM frota.configuracao WHERE empresa_id = @e
                """, con))
            {
                cmd.Parameters.AddWithValue("e", empresa);
                await using var r = await cmd.ExecuteReaderAsync();
                if (await r.ReadAsync() && EhAtual(g))
                {
                    DiasAviso = r.GetInt16(0).ToString();
                    ToleranciaConsumo = Formato.Num(r.GetDecimal(1));
                    FatorRodoviario = r.GetDecimal(2).ToString("0.00", Formato.PtBr);
                    VelocidadeMedia = Formato.Num(r.GetDecimal(3));
                    UsarCentroCustoPorFrota = r.GetBoolean(4);
                }
            }

            await using (var cmd = new NpgsqlCommand("SELECT usa_centro_custo FROM fiscal.configuracao WHERE empresa_id = @e", con))
            {
                cmd.Parameters.AddWithValue("e", empresa);
                if (await cmd.ExecuteScalarAsync() is bool fcc && EhAtual(g))
                    FiscalUsaCentroCusto = fcc;
            }

            await using (var cmd = new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog','information_schema','public') AND table_type = 'BASE TABLE'),
                       (SELECT count(*) FROM pg_constraint WHERE contype = 'f'),
                       (SELECT count(*) FROM pg_indexes WHERE schemaname NOT IN ('pg_catalog','information_schema','public'))
                """, con))
            await using (var r = await cmd.ExecuteReaderAsync())
            {
                if (await r.ReadAsync() && EhAtual(g))
                    ResumoIntegridade = $"Banco verificado: {r.GetInt64(0)} tabelas, {r.GetInt64(1)} chaves estrangeiras e {r.GetInt64(2)} índices ativos.";
            }
        }
        catch (Exception ex)
        {
            Erros.Add($"Não foi possível carregar as configurações iniciais: {ex.Message}");
        }
    }

    [RelayCommand]
    private void AbrirCadastroEmpresa() => main.AbrirTela(TelasComuns.Empresas);

    [RelayCommand]
    private Task ConcluirAsync() => ExecutarAsync(async (app, empresa, _) =>
    {
        if (!ModuloContabil && !ModuloFiscal && !ModuloFrota && !ModuloErp)
        {
            Erros.Add("Mantenha pelo menos um módulo ativo para a empresa.");
            return;
        }
        if (!int.TryParse(DiasAviso.Trim(), out var dias) || dias is < 1 or > 365)
        {
            Erros.Add("Antecedência de avisos deve estar entre 1 e 365 dias.");
            return;
        }
        var tol = Formato.LerValor(ToleranciaConsumo) ?? 15m;
        if (tol is < 0 or > 100) { Erros.Add("Tolerância de consumo deve estar entre 0 e 100%."); return; }
        var fator = Formato.LerValor(FatorRodoviario) ?? 1.25m;
        if (fator is < 1 or > 3) { Erros.Add("Fator rodoviário deve estar entre 1,00 e 3,00."); return; }
        var vel = Formato.LerValor(VelocidadeMedia) ?? 60m;
        if (vel is < 10 or > 130) { Erros.Add("Velocidade média deve estar entre 10 e 130 km/h."); return; }

        var mascPlano = string.IsNullOrWhiteSpace(MascaraPlano) ? null : MascaraPlano.Trim();
        var mascCc = string.IsNullOrWhiteSpace(MascaraCentroCusto) ? null : MascaraCentroCusto.Trim();
        var usaCc = UsaCentroCusto || UsarCentroCustoPorFrota || FiscalUsaCentroCusto;

        await using var con = await app.DataSource.OpenConnectionAsync();
        await using (var tx = await con.BeginTransactionAsync())
        {
            await using (var cmd = new NpgsqlCommand("""
                UPDATE core.empresa
                   SET modulo_contabil = @mc,
                       modulo_fiscal = @mf,
                       modulo_frota = @mfr,
                       modulo_erp = @me,
                       usa_centro_custo = @cc,
                       usa_gerencial = usa_gerencial OR @cc,
                       usa_participantes = @part,
                       mascara_plano = COALESCE(@mp, mascara_plano),
                       mascara_centro_custo = COALESCE(@mcc, mascara_centro_custo),
                       configuracao_inicial_concluida = TRUE
                 WHERE id = @e
                """, con, tx))
            {
                cmd.Parameters.AddWithValue("mc", ModuloContabil);
                cmd.Parameters.AddWithValue("mf", ModuloFiscal);
                cmd.Parameters.AddWithValue("mfr", ModuloFrota);
                cmd.Parameters.AddWithValue("me", ModuloErp);
                cmd.Parameters.AddWithValue("cc", usaCc);
                cmd.Parameters.AddWithValue("part", UsaParticipantes);
                cmd.Parameters.AddWithValue("mp", (object?)mascPlano ?? DBNull.Value);
                cmd.Parameters.AddWithValue("mcc", (object?)mascCc ?? DBNull.Value);
                cmd.Parameters.AddWithValue("e", empresa);
                await cmd.ExecuteNonQueryAsync();
            }

            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO frota.configuracao (empresa_id, dias_aviso, tolerancia_consumo, fator_rodoviario, velocidade_media, usar_centro_custo_por_frota)
                VALUES (@e, @d, @t, @f, @v, @ccf)
                ON CONFLICT (empresa_id) DO UPDATE
                   SET dias_aviso = EXCLUDED.dias_aviso,
                       tolerancia_consumo = EXCLUDED.tolerancia_consumo,
                       fator_rodoviario = EXCLUDED.fator_rodoviario,
                       velocidade_media = EXCLUDED.velocidade_media,
                       usar_centro_custo_por_frota = EXCLUDED.usar_centro_custo_por_frota
                """, con, tx))
            {
                cmd.Parameters.AddWithValue("e", empresa);
                cmd.Parameters.AddWithValue("d", (short)dias);
                cmd.Parameters.AddWithValue("t", tol);
                cmd.Parameters.AddWithValue("f", fator);
                cmd.Parameters.AddWithValue("v", vel);
                cmd.Parameters.AddWithValue("ccf", UsarCentroCustoPorFrota);
                await cmd.ExecuteNonQueryAsync();
            }

            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO fiscal.configuracao (empresa_id, usa_centro_custo)
                VALUES (@e, @cc)
                ON CONFLICT (empresa_id) DO UPDATE SET usa_centro_custo = EXCLUDED.usa_centro_custo
                """, con, tx))
            {
                cmd.Parameters.AddWithValue("e", empresa);
                cmd.Parameters.AddWithValue("cc", FiscalUsaCentroCusto && usaCc);
                await cmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        if (OtimizarBanco)
        {
            await using var cmdAnalyze = new NpgsqlCommand("ANALYZE;", con);
            await cmdAnalyze.ExecuteNonQueryAsync();
        }

        Obrigatoria = false;
        Mensagem = OtimizarBanco
            ? "Configurações iniciais salvas e banco de dados otimizado (ANALYZE). Sistema liberado!"
            : "Configurações iniciais salvas. Sistema liberado!";
        await main.AoConcluirConfiguracaoInicialEmpresaAsync();
    }, Permissao.AdministrarSistema);
}
