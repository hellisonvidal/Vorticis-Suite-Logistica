-- 097: Centro de custos nos cadastros (veículos, motoristas, participantes e produtos)
-- e amarração automática de centro de custo por frota.

ALTER TABLE frota.veiculo
    ADD COLUMN IF NOT EXISTS centro_custo_id BIGINT REFERENCES contabil.centro_custo(id) ON DELETE SET NULL;

ALTER TABLE frota.motorista
    ADD COLUMN IF NOT EXISTS centro_custo_id BIGINT REFERENCES contabil.centro_custo(id) ON DELETE SET NULL;

ALTER TABLE core.participante
    ADD COLUMN IF NOT EXISTS centro_custo_id BIGINT REFERENCES contabil.centro_custo(id) ON DELETE SET NULL;

ALTER TABLE fiscal.produto
    ADD COLUMN IF NOT EXISTS centro_custo_id BIGINT REFERENCES contabil.centro_custo(id) ON DELETE SET NULL;

ALTER TABLE frota.configuracao
    ADD COLUMN IF NOT EXISTS usar_centro_custo_por_frota BOOLEAN NOT NULL DEFAULT TRUE;

CREATE INDEX IF NOT EXISTS ix_frota_veiculo_cc ON frota.veiculo (empresa_id, centro_custo_id) WHERE centro_custo_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_frota_motorista_cc ON frota.motorista (empresa_id, centro_custo_id) WHERE centro_custo_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_core_participante_cc ON core.participante (empresa_id, centro_custo_id) WHERE centro_custo_id IS NOT NULL;
