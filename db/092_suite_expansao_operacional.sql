-- 092: expansão operacional e financeira da suíte:
--   * Integração bancária (CNAB 240/400, Pix BR Code e extrato OFX/CSV para conciliação).
--   * Controle de pneus (vida útil, eixos, rodízio, recapagem e custo/km).
--   * Acertos de motorista e comissões sobre fretes.
--   * Configuração e histórico de envio de e-mail SMTP (DANFE/DANFSE/DACTE/XML).
--   * Agendamento de backup automático e sincronização DistDFe.

-- 1. Integração bancária
CREATE TABLE fiscal.conta_bancaria_config (
    empresa_id       BIGINT        PRIMARY KEY REFERENCES core.empresa(id) ON DELETE CASCADE,
    codigo_banco     CHAR(3)       NOT NULL DEFAULT '001' CHECK (codigo_banco ~ '^[0-9]{3}$'),
    agencia          VARCHAR(10)   NOT NULL DEFAULT '0001',
    conta            VARCHAR(20)   NOT NULL DEFAULT '00001',
    carteira         VARCHAR(10)   NOT NULL DEFAULT '17',
    convenio         VARCHAR(20),
    chave_pix        VARCHAR(140),
    cidade_pix       VARCHAR(30)   NOT NULL DEFAULT 'SAO PAULO',
    ultimo_lote_cnab INTEGER       NOT NULL DEFAULT 0 CHECK (ultimo_lote_cnab >= 0),
    atualizado_em    TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.conta_bancaria_config
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.extrato_movimento (
    id             BIGSERIAL     PRIMARY KEY,
    empresa_id     BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    origem         VARCHAR(10)   NOT NULL CHECK (origem IN ('OFX', 'CSV', 'CNAB')),
    fitid          VARCHAR(80)   NOT NULL,
    data_movimento DATE          NOT NULL,
    historico      VARCHAR(240)  NOT NULL,
    valor          NUMERIC(15,2) NOT NULL CHECK (valor <> 0),
    tipo           CHAR(1)       NOT NULL CHECK (tipo IN ('C', 'D')),
    duplicata_id   BIGINT        REFERENCES fiscal.duplicata(id) ON DELETE SET NULL,
    conciliado_em  TIMESTAMPTZ,
    importado_em   TIMESTAMPTZ   NOT NULL DEFAULT now(),
    importado_por  BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL,
    UNIQUE (empresa_id, fitid)
);
CREATE INDEX ix_extrato_movimento_emp_data ON fiscal.extrato_movimento (empresa_id, data_movimento DESC);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.extrato_movimento
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

-- 2. Controle de pneus
CREATE TABLE frota.pneu (
    id               BIGSERIAL     PRIMARY KEY,
    empresa_id       BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    numero_fogo      VARCHAR(30)   NOT NULL,
    marca            VARCHAR(60)   NOT NULL,
    medida           VARCHAR(30)   NOT NULL,
    dot              VARCHAR(16),
    valor_aquisicao  NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_aquisicao >= 0),
    custo_recapagens NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (custo_recapagens >= 0),
    km_acumulado     INTEGER       NOT NULL DEFAULT 0 CHECK (km_acumulado >= 0),
    sulco_mm         NUMERIC(5,2)  NOT NULL DEFAULT 16.00 CHECK (sulco_mm >= 0 AND sulco_mm <= 40),
    vida_recapagem   SMALLINT      NOT NULL DEFAULT 0 CHECK (vida_recapagem BETWEEN 0 AND 5),
    situacao         VARCHAR(12)   NOT NULL DEFAULT 'ESTOQUE' CHECK (situacao IN ('ESTOQUE', 'EM_USO', 'RECAPAGEM', 'SUCATA')),
    veiculo_id       BIGINT        REFERENCES frota.veiculo(id) ON DELETE SET NULL,
    posicao          VARCHAR(12),
    km_instalacao    INTEGER       CHECK (km_instalacao IS NULL OR km_instalacao >= 0),
    criado_em        TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (empresa_id, numero_fogo),
    CONSTRAINT ck_pneu_em_uso CHECK (situacao <> 'EM_USO' OR (veiculo_id IS NOT NULL AND posicao IS NOT NULL))
);
CREATE INDEX ix_pneu_empresa_veiculo ON frota.pneu (empresa_id, veiculo_id);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON frota.pneu
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE frota.pneu_evento (
    id             BIGSERIAL     PRIMARY KEY,
    empresa_id     BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    pneu_id        BIGINT        NOT NULL REFERENCES frota.pneu(id) ON DELETE CASCADE,
    tipo           VARCHAR(12)   NOT NULL CHECK (tipo IN ('INSTALACAO', 'RODIZIO', 'RECAPAGEM', 'MEDICAO', 'RETIRADA', 'BAIXA')),
    data_evento    DATE          NOT NULL DEFAULT CURRENT_DATE,
    veiculo_id     BIGINT        REFERENCES frota.veiculo(id) ON DELETE SET NULL,
    posicao        VARCHAR(12),
    km_veiculo     INTEGER       CHECK (km_veiculo IS NULL OR km_veiculo >= 0),
    sulco_mm       NUMERIC(5,2)  CHECK (sulco_mm IS NULL OR (sulco_mm >= 0 AND sulco_mm <= 40)),
    custo          NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (custo >= 0),
    observacao     VARCHAR(240),
    registrado_em  TIMESTAMPTZ   NOT NULL DEFAULT now(),
    registrado_por BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON frota.pneu_evento
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

-- 3. Acertos de motorista e comissões
CREATE TABLE frota.acerto_motorista (
    id                   BIGSERIAL     PRIMARY KEY,
    empresa_id           BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    motorista_id         BIGINT        NOT NULL REFERENCES frota.motorista(id) ON DELETE RESTRICT,
    periodo_inicio       DATE          NOT NULL,
    periodo_fim          DATE          NOT NULL,
    percentual_comissao  NUMERIC(6,2)  NOT NULL DEFAULT 0 CHECK (percentual_comissao BETWEEN 0 AND 100),
    total_fretes         NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (total_fretes >= 0),
    valor_comissao       NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_comissao >= 0),
    valor_diarias        NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_diarias >= 0),
    valor_despesas       NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_despesas >= 0),
    valor_adiantamentos  NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_adiantamentos >= 0),
    valor_liquido        NUMERIC(15,2) NOT NULL DEFAULT 0,
    situacao             VARCHAR(10)   NOT NULL DEFAULT 'ABERTO' CHECK (situacao IN ('ABERTO', 'FECHADO', 'CANCELADO')),
    observacao           VARCHAR(300),
    fechado_em           TIMESTAMPTZ,
    criado_em            TIMESTAMPTZ   NOT NULL DEFAULT now(),
    criado_por           BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL,
    CONSTRAINT ck_acerto_periodo CHECK (periodo_fim >= periodo_inicio),
    CONSTRAINT ck_acerto_fechado CHECK ((situacao = 'FECHADO') = (fechado_em IS NOT NULL))
);
CREATE INDEX ix_acerto_motorista_emp ON frota.acerto_motorista (empresa_id, periodo_fim DESC);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON frota.acerto_motorista
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE frota.acerto_item (
    id         BIGSERIAL     PRIMARY KEY,
    acerto_id  BIGINT        NOT NULL REFERENCES frota.acerto_motorista(id) ON DELETE CASCADE,
    tipo       VARCHAR(14)   NOT NULL CHECK (tipo IN ('ADIANTAMENTO', 'DESPESA', 'DESCONTO', 'BONUS')),
    data_item  DATE          NOT NULL,
    descricao  VARCHAR(180)  NOT NULL,
    valor      NUMERIC(15,2) NOT NULL CHECK (valor > 0)
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON frota.acerto_item
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

-- 4. Configuração e log de e-mail SMTP
CREATE TABLE core.email_configuracao (
    empresa_id             BIGINT        PRIMARY KEY REFERENCES core.empresa(id) ON DELETE CASCADE,
    servidor_smtp          VARCHAR(140)  NOT NULL,
    porta                  INTEGER       NOT NULL DEFAULT 587 CHECK (porta BETWEEN 1 AND 65535),
    usar_ssl               BOOLEAN       NOT NULL DEFAULT TRUE,
    usuario_smtp           VARCHAR(140),
    senha_smtp             VARCHAR(240),
    remetente_email        VARCHAR(140)  NOT NULL,
    remetente_nome         VARCHAR(120)  NOT NULL,
    enviar_automatico_nfe  BOOLEAN       NOT NULL DEFAULT FALSE,
    enviar_automatico_cte  BOOLEAN       NOT NULL DEFAULT FALSE,
    atualizado_em          TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON core.email_configuracao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE core.email_envio (
    id             BIGSERIAL     PRIMARY KEY,
    empresa_id     BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    destinatario   VARCHAR(200)  NOT NULL,
    assunto        VARCHAR(200)  NOT NULL,
    tipo_documento VARCHAR(20),
    chave          VARCHAR(60),
    sucesso        BOOLEAN       NOT NULL,
    mensagem       VARCHAR(500),
    enviado_em     TIMESTAMPTZ   NOT NULL DEFAULT now(),
    enviado_por    BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL
);
CREATE INDEX ix_email_envio_emp ON core.email_envio (empresa_id, enviado_em DESC);

-- 5. Agendamento de backup automático e DistDFe
CREATE TABLE core.backup_agendamento (
    id                        SMALLINT      PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    pasta_destino             VARCHAR(300)  NOT NULL DEFAULT '',
    intervalo_horas           INTEGER       NOT NULL DEFAULT 24 CHECK (intervalo_horas BETWEEN 1 AND 720),
    retencao_arquivos         INTEGER       NOT NULL DEFAULT 14 CHECK (retencao_arquivos BETWEEN 1 AND 365),
    sincronizar_distdfe_horas INTEGER       NOT NULL DEFAULT 4 CHECK (sincronizar_distdfe_horas BETWEEN 0 AND 168),
    ativo                     BOOLEAN       NOT NULL DEFAULT FALSE,
    ultimo_backup_em          TIMESTAMPTZ,
    ultima_sinc_distdfe_em    TIMESTAMPTZ,
    atualizado_em             TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON core.backup_agendamento
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();
