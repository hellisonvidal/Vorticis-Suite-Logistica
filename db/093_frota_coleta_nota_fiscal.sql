-- 093_frota_coleta_nota_fiscal.sql
-- Número ou chave da nota fiscal vinculada à ordem/agenda de coleta.

ALTER TABLE frota.coleta
    ADD COLUMN IF NOT EXISTS nota_fiscal TEXT;
