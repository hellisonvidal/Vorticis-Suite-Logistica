-- =============================================================================
-- Vorticis Suite Logística — Emissão de NFS-e pelo padrão nacional (Sefin Nacional / Emissor Nacional)
--   * fiscal.nfse_configuracao: ambiente (1 Produção / 2 Produção restrita), série e próximo número da DPS,
--     dados do prestador (município emissor, inscrição municipal, Simples Nacional) e valores padrão do serviço.
--   * fiscal.nfse_emitida: a DPS enviada e a NFS-e devolvida (chave de acesso de 50 dígitos, XML autorizado, cancelamento 101101).
--   * fiscal.nfse_transmissao: histórico imutável (auditoria) de cada tentativa de emissão ou cancelamento.
-- =============================================================================

CREATE TABLE fiscal.nfse_configuracao (
    empresa_id             BIGINT        PRIMARY KEY REFERENCES core.empresa(id) ON DELETE CASCADE,
    ambiente               SMALLINT      NOT NULL DEFAULT 2 CHECK (ambiente IN (1, 2)),
    serie                  INTEGER       NOT NULL DEFAULT 1 CHECK (serie BETWEEN 1 AND 99999),
    proximo_numero         BIGINT        NOT NULL DEFAULT 1 CHECK (proximo_numero >= 1),
    cod_municipio_emissor  CHAR(7)       CHECK (cod_municipio_emissor IS NULL OR cod_municipio_emissor ~ '^[0-9]{7}$'),
    inscricao_municipal    VARCHAR(15),
    optante_simples        SMALLINT      NOT NULL DEFAULT 3 CHECK (optante_simples IN (1, 2, 3)),   -- 1 não optante, 2 MEI, 3 ME/EPP
    regime_especial        SMALLINT      NOT NULL DEFAULT 0 CHECK (regime_especial BETWEEN 0 AND 6),
    codigo_trib_nacional   CHAR(6)       CHECK (codigo_trib_nacional IS NULL OR codigo_trib_nacional ~ '^[0-9]{6}$'),
    aliquota_iss           NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (aliquota_iss BETWEEN 0 AND 5)
);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfse_configuracao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.nfse_emitida (
    id                     BIGSERIAL     PRIMARY KEY,
    empresa_id             BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    ambiente               SMALLINT      NOT NULL CHECK (ambiente IN (1, 2)),
    serie                  INTEGER       NOT NULL,
    numero_dps             BIGINT        NOT NULL,
    id_dps                 VARCHAR(45)   NOT NULL,
    chave                  CHAR(50)      NOT NULL CHECK (chave ~ '^[0-9]{50}$'),
    emissao                TIMESTAMPTZ   NOT NULL,
    competencia            DATE          NOT NULL,
    tomador_documento      VARCHAR(14)   NOT NULL CHECK (tomador_documento ~ '^([0-9]{11}|[0-9]{14})$'),
    tomador_nome           VARCHAR(150)  NOT NULL,
    tomador_email          VARCHAR(80),
    codigo_trib_nacional   CHAR(6)       NOT NULL CHECK (codigo_trib_nacional ~ '^[0-9]{6}$'),
    descricao              TEXT          NOT NULL,
    valor_servico          NUMERIC(15,2) NOT NULL CHECK (valor_servico > 0),
    aliquota_iss           NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (aliquota_iss BETWEEN 0 AND 5),
    retencao_iss           SMALLINT      NOT NULL DEFAULT 1 CHECK (retencao_iss IN (1, 2, 3)),
    situacao               VARCHAR(10)   NOT NULL DEFAULT 'AUTORIZADA' CHECK (situacao IN ('AUTORIZADA', 'CANCELADA')),
    xml_dps                TEXT          NOT NULL,
    xml_nfse               TEXT          NOT NULL,
    xml_cancelamento       TEXT,
    motivo_cancelamento    VARCHAR(255),
    cancelada_em           TIMESTAMPTZ,
    emitida_por            BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL,
    criada_em              TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CONSTRAINT uq_nfse_numero UNIQUE (empresa_id, ambiente, serie, numero_dps),
    CONSTRAINT uq_nfse_chave  UNIQUE (empresa_id, chave),
    CONSTRAINT ck_nfse_cancelamento CHECK ((situacao = 'CANCELADA') = (cancelada_em IS NOT NULL))
);

CREATE INDEX ix_nfse_emitida_empresa ON fiscal.nfse_emitida (empresa_id, emissao DESC);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfse_emitida
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.nfse_transmissao (
    id              BIGSERIAL     PRIMARY KEY,
    empresa_id      BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    acao            VARCHAR(12)   NOT NULL CHECK (acao IN ('EMISSAO', 'CANCELAMENTO')),
    ambiente        SMALLINT      NOT NULL CHECK (ambiente IN (1, 2)),
    id_dps          VARCHAR(45),
    chave           CHAR(50)      CHECK (chave IS NULL OR chave ~ '^[0-9]{50}$'),
    sucesso         BOOLEAN       NOT NULL,
    mensagem        VARCHAR(1000),
    xml_envio       TEXT          NOT NULL,
    retorno         TEXT,
    enviado_em      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    enviado_por     BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL
);

CREATE INDEX ix_nfse_transmissao_empresa ON fiscal.nfse_transmissao (empresa_id, enviado_em DESC);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfse_transmissao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();
