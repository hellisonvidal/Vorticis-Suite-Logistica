-- 090: eventos fiscais complementares e NF-e com mais tributos.
--   * fiscal.nfe_emitida: frete, IPI e ICMS-ST gravados; fiscal.nfe_transmissao aceita CONSULTA, INUTILIZACAO e CCE.
--   * fiscal.nfe_carta_correcao (CC-e 110110) e fiscal.nfe_inutilizacao (faixas de numeração inutilizadas).
--   * tms.transmissao_sefaz aceita CCE (carta de correção do CT-e) e CONDUTOR (inclusão de condutor no MDF-e).
--   * tms.cte_carta_correcao, tms.manifesto_condutor e tms.cte_averbacao (registro da averbação do seguro de cada CT-e).

ALTER TABLE fiscal.nfe_emitida
    ADD COLUMN valor_frete NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (valor_frete >= 0),
    ADD COLUMN ipi         NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (ipi >= 0),
    ADD COLUMN icms_st     NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (icms_st >= 0);

ALTER TABLE fiscal.nfe_transmissao DROP CONSTRAINT IF EXISTS nfe_transmissao_acao_check;
ALTER TABLE fiscal.nfe_transmissao
    ADD CONSTRAINT nfe_transmissao_acao_check CHECK (acao IN ('AUTORIZACAO', 'CANCELAMENTO', 'CONSULTA', 'INUTILIZACAO', 'CCE'));

CREATE TABLE fiscal.nfe_carta_correcao (
    id           BIGSERIAL    PRIMARY KEY,
    empresa_id   BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    nfe_id       BIGINT       NOT NULL REFERENCES fiscal.nfe_emitida(id) ON DELETE CASCADE,
    sequencia    SMALLINT     NOT NULL CHECK (sequencia BETWEEN 1 AND 20),
    texto        VARCHAR(1000) NOT NULL CHECK (length(texto) BETWEEN 15 AND 1000),
    protocolo    VARCHAR(20),
    xml_evento   TEXT         NOT NULL,
    enviada_em   TIMESTAMPTZ  NOT NULL DEFAULT now(),
    enviada_por  BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL,
    UNIQUE (nfe_id, sequencia)
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfe_carta_correcao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE fiscal.nfe_inutilizacao (
    id              BIGSERIAL    PRIMARY KEY,
    empresa_id      BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    ambiente        SMALLINT     NOT NULL CHECK (ambiente IN (1, 2)),
    serie           SMALLINT     NOT NULL CHECK (serie BETWEEN 0 AND 999),
    numero_inicial  BIGINT       NOT NULL CHECK (numero_inicial >= 1),
    numero_final    BIGINT       NOT NULL,
    justificativa   VARCHAR(255) NOT NULL CHECK (length(justificativa) >= 15),
    protocolo       VARCHAR(20)  NOT NULL,
    xml_inutilizacao TEXT        NOT NULL,
    inutilizada_em  TIMESTAMPTZ  NOT NULL DEFAULT now(),
    inutilizada_por BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL,
    CONSTRAINT ck_nfe_inut_faixa CHECK (numero_final >= numero_inicial AND numero_final <= 999999999)
);
CREATE INDEX ix_nfe_inutilizacao_empresa ON fiscal.nfe_inutilizacao (empresa_id, serie, numero_inicial);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON fiscal.nfe_inutilizacao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

ALTER TABLE tms.transmissao_sefaz DROP CONSTRAINT IF EXISTS transmissao_sefaz_acao_check;
ALTER TABLE tms.transmissao_sefaz
    ADD CONSTRAINT transmissao_sefaz_acao_check CHECK (acao IN ('AUTORIZACAO', 'CANCELAMENTO', 'ENCERRAMENTO', 'CCE', 'CONDUTOR'));

CREATE TABLE tms.cte_carta_correcao (
    id           BIGSERIAL    PRIMARY KEY,
    empresa_id   BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    cte_id       BIGINT       NOT NULL REFERENCES tms.cte(id) ON DELETE CASCADE,
    sequencia    SMALLINT     NOT NULL CHECK (sequencia BETWEEN 1 AND 20),
    grupo        VARCHAR(30)  NOT NULL,
    campo        VARCHAR(30)  NOT NULL,
    valor        VARCHAR(500) NOT NULL,
    protocolo    VARCHAR(20),
    enviada_em   TIMESTAMPTZ  NOT NULL DEFAULT now(),
    enviada_por  BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL,
    UNIQUE (cte_id, sequencia)
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON tms.cte_carta_correcao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

CREATE TABLE tms.manifesto_condutor (
    id           BIGSERIAL    PRIMARY KEY,
    empresa_id   BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    manifesto_id BIGINT       NOT NULL REFERENCES tms.manifesto(id) ON DELETE CASCADE,
    sequencia    SMALLINT     NOT NULL CHECK (sequencia BETWEEN 1 AND 20),
    nome         VARCHAR(60)  NOT NULL,
    cpf          CHAR(11)     NOT NULL CHECK (cpf ~ '^[0-9]{11}$'),
    protocolo    VARCHAR(20),
    incluido_em  TIMESTAMPTZ  NOT NULL DEFAULT now(),
    incluido_por BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL,
    UNIQUE (manifesto_id, sequencia)
);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON tms.manifesto_condutor
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();

-- Averbação do seguro de cada CT-e (número devolvido pela averbadora/seguradora); o registro é feito pela transportadora.
CREATE TABLE tms.cte_averbacao (
    id                BIGSERIAL    PRIMARY KEY,
    empresa_id        BIGINT       NOT NULL REFERENCES core.empresa(id) ON DELETE CASCADE,
    cte_id            BIGINT       NOT NULL REFERENCES tms.cte(id) ON DELETE CASCADE,
    averbadora        VARCHAR(60)  NOT NULL,
    numero_averbacao  VARCHAR(40)  NOT NULL,
    protocolo         VARCHAR(40),
    valor_segurado    NUMERIC(15,2) NOT NULL CHECK (valor_segurado >= 0),
    averbada_em       TIMESTAMPTZ  NOT NULL DEFAULT now(),
    averbada_por      BIGINT       REFERENCES core.usuario(id) ON DELETE SET NULL,
    UNIQUE (cte_id, numero_averbacao)
);
CREATE INDEX ix_cte_averbacao_empresa ON tms.cte_averbacao (empresa_id, cte_id);
CREATE TRIGGER trg_auditoria AFTER INSERT OR UPDATE OR DELETE ON tms.cte_averbacao
    FOR EACH ROW EXECUTE FUNCTION core.fn_auditoria();
