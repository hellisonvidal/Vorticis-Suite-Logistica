-- =============================================================================
-- Vorticis Suite Logística — Emissão de NF-e 4.00 na SEFAZ (com SVC-AN/SVC-RS e IBS/CBS)
-- e grupo IBS/CBS na DPS da NFS-e Nacional (EC 132/2023 e LC 214/2025)
--   * fiscal.nfse_configuracao / fiscal.nfse_emitida: opção incluir_ibs_cbs e valores de IBS/CBS.
--   * fiscal.nfe_configuracao: ambiente (padrão 2 = homologação), série, numeração, CRT, natureza da operação, SVC e IBS/CBS.
--   * fiscal.nfe_emitida: notas modelo 55 autorizadas (nfeProc), cancelamento (110111) e tributos.
--   * fiscal.nfe_transmissao: histórico de cada envio de autorização e cancelamento à SEFAZ.
--   * core.parametro_legal: sementes IBS_CBS_NFSE e IBS_CBS_NFE para as alíquotas de transição de 2026.
-- =============================================================================

ALTER TABLE fiscal.nfse_configuracao
    ADD COLUMN incluir_ibs_cbs BOOLEAN NOT NULL DEFAULT TRUE;

ALTER TABLE fiscal.nfse_emitida
    ADD COLUMN ibs_uf_pct         NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (ibs_uf_pct BETWEEN 0 AND 99),
    ADD COLUMN ibs_mun_pct        NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (ibs_mun_pct BETWEEN 0 AND 99),
    ADD COLUMN ibs                NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (ibs >= 0),
    ADD COLUMN cbs_pct            NUMERIC(5,2)  NOT NULL DEFAULT 0 CHECK (cbs_pct BETWEEN 0 AND 99),
    ADD COLUMN cbs                NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (cbs >= 0),
    ADD COLUMN cst_ibs_cbs        VARCHAR(3),
    ADD COLUMN class_trib_ibs_cbs VARCHAR(10);

CREATE TABLE fiscal.nfe_configuracao (
    empresa_id                  BIGINT        PRIMARY KEY REFERENCES core.empresa(id) ON DELETE CASCADE,
    ambiente                    SMALLINT      NOT NULL DEFAULT 2 CHECK (ambiente IN (1, 2)),
    serie                       INTEGER       NOT NULL DEFAULT 1 CHECK (serie BETWEEN 1 AND 999),
    proximo_numero              BIGINT        NOT NULL DEFAULT 1 CHECK (proximo_numero >= 1),
    crt                         SMALLINT      NOT NULL DEFAULT 1 CHECK (crt IN (1, 2, 3, 4)),
    natureza_operacao           VARCHAR(60)   NOT NULL DEFAULT 'VENDA DE MERCADORIA',
    contingencia_svc_automatica BOOLEAN       NOT NULL DEFAULT TRUE,
    incluir_ibs_cbs             BOOLEAN       NOT NULL DEFAULT TRUE
);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfe_configuracao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.nfe_emitida (
    id                     BIGSERIAL     PRIMARY KEY,
    empresa_id             BIGINT        NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    ambiente               SMALLINT      NOT NULL CHECK (ambiente IN (1, 2)),
    tipo_emissao           SMALLINT      NOT NULL DEFAULT 1 CHECK (tipo_emissao IN (1, 6, 7)),
    serie                  INTEGER       NOT NULL CHECK (serie BETWEEN 1 AND 999),
    numero                 BIGINT        NOT NULL CHECK (numero >= 1),
    chave                  CHAR(44)      NOT NULL CHECK (chave ~ '^[0-9]{44}$'),
    protocolo              VARCHAR(20)   NOT NULL,
    emissao                TIMESTAMPTZ   NOT NULL,
    natureza_operacao      VARCHAR(60)   NOT NULL,
    destinatario_documento VARCHAR(14)   NOT NULL CHECK (destinatario_documento ~ '^([0-9]{11}|[0-9]{14})$'),
    destinatario_nome      VARCHAR(150)  NOT NULL,
    destinatario_uf        CHAR(2)       NOT NULL,
    valor_produtos         NUMERIC(15,2) NOT NULL CHECK (valor_produtos > 0),
    valor_total            NUMERIC(15,2) NOT NULL CHECK (valor_total > 0),
    icms                   NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (icms >= 0),
    pis                    NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (pis >= 0),
    cofins                 NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (cofins >= 0),
    ibs                    NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (ibs >= 0),
    cbs                    NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (cbs >= 0),
    cst_ibs_cbs            VARCHAR(3),
    class_trib_ibs_cbs     VARCHAR(10),
    situacao               VARCHAR(10)   NOT NULL DEFAULT 'AUTORIZADA' CHECK (situacao IN ('AUTORIZADA', 'CANCELADA')),
    xml_nfe                TEXT          NOT NULL,
    xml_proc               TEXT          NOT NULL,
    xml_cancelamento       TEXT,
    protocolo_cancelamento VARCHAR(20),
    motivo_cancelamento    VARCHAR(255),
    cancelada_em           TIMESTAMPTZ,
    emitida_por            BIGINT        REFERENCES core.usuario(id) ON DELETE SET NULL,
    criada_em              TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (empresa_id, ambiente, serie, numero),
    UNIQUE (empresa_id, chave),
    CONSTRAINT ck_nfe_cancelamento CHECK ((situacao = 'CANCELADA') = (cancelada_em IS NOT NULL))
);

CREATE INDEX ix_nfe_emitida_empresa_emissao ON fiscal.nfe_emitida (empresa_id, emissao DESC);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfe_emitida
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.nfe_transmissao (
    id               BIGSERIAL    PRIMARY KEY,
    empresa_id       BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    acao             VARCHAR(16)  NOT NULL CHECK (acao IN ('AUTORIZACAO', 'CANCELAMENTO')),
    ambiente         SMALLINT     NOT NULL CHECK (ambiente IN (1, 2)),
    tipo_emissao     SMALLINT     NOT NULL DEFAULT 1 CHECK (tipo_emissao IN (1, 6, 7)),
    contingencia_svc BOOLEAN      NOT NULL DEFAULT FALSE,
    chave            CHAR(44)     CHECK (chave IS NULL OR chave ~ '^[0-9]{44}$'),
    cstat            INTEGER,
    motivo           VARCHAR(500),
    protocolo        VARCHAR(20),
    xml_envio        TEXT         NOT NULL,
    xml_retorno      TEXT,
    enviado_em       TIMESTAMPTZ  NOT NULL DEFAULT now(),
    enviado_por      BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL
);

CREATE INDEX ix_nfe_transmissao_empresa ON fiscal.nfe_transmissao (empresa_id, enviado_em DESC);

CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfe_transmissao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

INSERT INTO core.parametro_legal (chave, vigencia_inicio, valor, fundamento_legal) VALUES
    ('IBS_CBS_NFSE', DATE '2026-01-01',
     '{"cst": "000", "cClassTrib": "000001", "ibsUfPct": 0.10, "ibsMunPct": 0.00, "cbsPct": 0.90, "incluirNoXml": true}',
     'EC 132/2023, LC 214/2025 e NT SEFIN Nacional (alíquotas de transição 2026 na DPS da NFS-e: IBS 0,10% + CBS 0,90%)'),
    ('IBS_CBS_NFE', DATE '2026-01-01',
     '{"cst": "000", "cClassTrib": "000001", "ibsUfPct": 0.10, "ibsMunPct": 0.00, "cbsPct": 0.90, "incluirNoXml": true}',
     'EC 132/2023, LC 214/2025 e NT 2025.002 NF-e 4.00 (alíquotas de transição 2026 na NF-e: IBS UF 0,10% + CBS 0,90%)')
ON CONFLICT (chave, vigencia_inicio) DO NOTHING;
