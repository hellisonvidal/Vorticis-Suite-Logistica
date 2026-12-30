-- 096_amarracao_contabil.sql
-- Central de amarração contábil unificada por módulo e evento de negócio (Configurações › Contabilidade).

CREATE TABLE IF NOT EXISTS contabil.amarracao_modulo (
    id                        BIGSERIAL    PRIMARY KEY,
    empresa_id                BIGINT       NOT NULL REFERENCES core.empresa (id) ON DELETE CASCADE,
    modulo                    VARCHAR(40)  NOT NULL,
    evento                    VARCHAR(60)  NOT NULL,
    filtro                    VARCHAR(80),
    conta_debito              VARCHAR(40)  NOT NULL,
    conta_credito             VARCHAR(40)  NOT NULL,
    historico_padrao          VARCHAR(250) NOT NULL,
    usar_centro_custo_veiculo BOOLEAN      NOT NULL DEFAULT FALSE,
    modo_integracao           VARCHAR(20)  NOT NULL DEFAULT 'LOTE' CHECK (modo_integracao IN ('ONLINE', 'LOTE')),
    prioridade                INTEGER      NOT NULL DEFAULT 100,
    ativa                     BOOLEAN      NOT NULL DEFAULT TRUE,
    criado_em                 TIMESTAMPTZ  NOT NULL DEFAULT now(),
    atualizado_em             TIMESTAMPTZ  NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_amarracao_modulo_empresa
    ON contabil.amarracao_modulo (empresa_id, modulo, evento);
