-- 095_layouts_importacao_customizados.sql
-- Layouts customizados de importação de planilhas por módulo (Integrações › Layouts de importação de planilhas).

CREATE TABLE IF NOT EXISTS core.layout_importacao_customizado (
    id            BIGSERIAL    PRIMARY KEY,
    empresa_id    BIGINT       NOT NULL REFERENCES core.empresa (id) ON DELETE CASCADE,
    modulo        VARCHAR(40)  NOT NULL,
    destino       VARCHAR(60)  NOT NULL,
    nome          VARCHAR(150) NOT NULL,
    descricao     VARCHAR(300),
    separador     VARCHAR(5)   NOT NULL DEFAULT ';',
    colunas_json  TEXT         NOT NULL,
    criado_em     TIMESTAMPTZ  NOT NULL DEFAULT now(),
    atualizado_em TIMESTAMPTZ  NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_layout_importacao_customizado_empresa_modulo
    ON core.layout_importacao_customizado (empresa_id, modulo);
