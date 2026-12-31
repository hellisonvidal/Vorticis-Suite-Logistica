-- 098: Integridade referencial, índices de chaves estrangeiras para performance
-- e controle de configuração inicial obrigatória na instalação.

-- 1) Controle de conclusão da configuração inicial por empresa (instalações novas começam como FALSE).
ALTER TABLE core.empresa
    ADD COLUMN IF NOT EXISTS configuracao_inicial_concluida BOOLEAN NOT NULL DEFAULT FALSE;

-- Empresas pré-existentes que já possuem lançamentos contábeis ou documentos fiscais já foram configuradas.
UPDATE core.empresa e
   SET configuracao_inicial_concluida = TRUE
 WHERE NOT configuracao_inicial_concluida
   AND (EXISTS (SELECT 1 FROM contabil.lancamento l WHERE l.empresa_id = e.id)
     OR EXISTS (SELECT 1 FROM fiscal.documento d WHERE d.empresa_id = e.id));

-- 2) Integridade referencial: chaves estrangeiras ausentes em folha.contabilizacao -> contabil.lancamento.
DO $$
BEGIN
    -- Higieniza eventuais referências órfãs antes de criar a FK
    UPDATE folha.contabilizacao fc
       SET lancamento_id = NULL
     WHERE lancamento_id IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM contabil.lancamento l WHERE l.id = fc.lancamento_id);

    UPDATE folha.contabilizacao fc
       SET estorno_id = NULL
     WHERE estorno_id IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM contabil.lancamento l WHERE l.id = fc.estorno_id);

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_folha_contabilizacao_lancamento') THEN
        ALTER TABLE folha.contabilizacao
            ADD CONSTRAINT fk_folha_contabilizacao_lancamento
            FOREIGN KEY (lancamento_id) REFERENCES contabil.lancamento(id) ON DELETE SET NULL;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_folha_contabilizacao_estorno') THEN
        ALTER TABLE folha.contabilizacao
            ADD CONSTRAINT fk_folha_contabilizacao_estorno
            FOREIGN KEY (estorno_id) REFERENCES contabil.lancamento(id) ON DELETE SET NULL;
    END IF;
END $$;

-- 3) Índices em referências polimórficas e auditoria para acelerar consultas por empresa/origem.
CREATE INDEX IF NOT EXISTS ix_core_auditoria_empresa ON core.auditoria (empresa_id, id DESC) WHERE empresa_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_contabil_lancamento_doc_origem ON contabil.lancamento (empresa_id, documento_origem_id) WHERE documento_origem_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_tms_transmissao_documento ON tms.transmissao_sefaz (empresa_id, documento_id);

-- 4) Indexação automática de todas as chaves estrangeiras sem índice em todos os schemas da suíte
--    (elimina sequential scans em JOINs, filtros por FK e verificações de DELETE/UPDATE).
DO $$
DECLARE
    r RECORD;
    v_idx_name TEXT;
    v_cols TEXT;
BEGIN
    FOR r IN
        WITH fks AS (
            SELECT con.conrelid,
                   n.nspname AS schema_name,
                   c.relname AS table_name,
                   con.conname,
                   con.conkey,
                   array_agg(att.attname ORDER BY u.ord) AS col_names
              FROM pg_constraint con
              JOIN pg_class c ON c.oid = con.conrelid
              JOIN pg_namespace n ON n.oid = c.relnamespace
              CROSS JOIN LATERAL unnest(con.conkey) WITH ORDINALITY AS u(attnum, ord)
              JOIN pg_attribute att ON att.attrelid = con.conrelid AND att.attnum = u.attnum
             WHERE con.contype = 'f'
               AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'public')
             GROUP BY con.conrelid, n.nspname, c.relname, con.conname, con.conkey
        )
        SELECT f.schema_name, f.table_name, f.conname, f.col_names
          FROM fks f
         WHERE NOT EXISTS (
             SELECT 1
               FROM pg_index i
              WHERE i.indrelid = f.conrelid
                AND i.indisvalid
                AND (i.indkey::smallint[])[0:array_length(f.conkey, 1)-1] = f.conkey
         )
         ORDER BY f.schema_name, f.table_name, f.conname
    LOOP
        v_idx_name := 'ix_fk_' || r.table_name || '_' || array_to_string(r.col_names, '_');
        IF length(v_idx_name) > 63 THEN
            v_idx_name := left(v_idx_name, 54) || '_' || substr(md5(r.schema_name || '.' || r.table_name || '.' || r.conname), 1, 8);
        END IF;
        SELECT string_agg(quote_ident(col), ', ') INTO v_cols FROM unnest(r.col_names) AS col;
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON %I.%I (%s)',
                       v_idx_name, r.schema_name, r.table_name, v_cols);
    END LOOP;
END $$;

ANALYZE;
