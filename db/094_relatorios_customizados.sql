-- 094_relatorios_customizados.sql
-- Modelos de relatórios customizados por módulo criados em Configurações › Relatórios.

CREATE TABLE IF NOT EXISTS core.relatorio_customizado (
    id            BIGSERIAL    PRIMARY KEY,
    empresa_id    BIGINT       NOT NULL REFERENCES core.empresa (id) ON DELETE CASCADE,
    modulo        VARCHAR(40)  NOT NULL,
    fonte_dados   VARCHAR(60)  NOT NULL,
    nome          VARCHAR(150) NOT NULL,
    descricao     VARCHAR(300),
    colunas_json  TEXT         NOT NULL,
    criado_em     TIMESTAMPTZ  NOT NULL DEFAULT now(),
    atualizado_em TIMESTAMPTZ  NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_relatorio_customizado_empresa_modulo
    ON core.relatorio_customizado (empresa_id, modulo);
