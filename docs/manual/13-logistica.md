# Vorticis Suite Logística

O **Vorticis Suite Logística** é o programa da transportadora. Ele reúne **oito módulos na mesma janela**, cada um com os seus menus, a sua cor e o seu ícone. Você entra uma vez só (o login vale para todos os módulos) e passa de um módulo para o outro com um clique. As telas são as mesmas dos módulos do Vorticis, com as mesmas regras e o mesmo banco de dados.

| Módulo | Ícone e cor | O que tem | Detalhes no manual |
|---|---|---|---|
| **Frotas** | caminhão, azul | **Transportadoras** (só neste módulo) e os cadastros de veículos, motoristas, frotas, documentos e vencimentos; *Operação*: abastecimentos, viagens, diárias e pedágio; *Manutenção*: ordens de serviço, autorização de serviços, planos de manutenção e peças e serviços; *Monitores*: [monitor de multas de trânsito](12-frota.md#monitor-de-multas-de-transito); relatórios e gráficos da frota e da manutenção | [Frota](12-frota.md) |
| **Transporte** | rota com marcador, verde-água | O TMS: tabelas de frete e **rotas**; *Operação*: cotações de frete, entregas e ocorrências, [roteirizador](14-tms.md#roteirizador) e [CIOT](14-tms.md#ciot-operacoes-de-transporte); *Coletas*: [agenda de coletas](12-frota.md#agenda-de-coletas) e [ordens de coleta](12-frota.md#ordens-de-coleta); relatórios e gráficos do transporte | [TMS](14-tms.md) |
| **Faturamento** | nota fiscal, laranja | Produtos e serviços, [regras fiscais](05-fiscal.md#regras-fiscais) e formas de pagamento; *Faturamento*: CT-e e MDF-e (com transmissão à SEFAZ), faturas de frete, pedidos de venda, notas fiscais de saída, [emissão de NF-e na SEFAZ](05-fiscal.md#emissao-de-nf-e-sefaz), [NFS-e](05-fiscal.md#nfs-e-notas-fiscais-de-servico) e [emissão de NFS-e no Emissor Nacional](05-fiscal.md#emissao-de-nfs-e-emissor-nacional); relatórios de conhecimentos, faturas, vendas e recebimentos | [TMS](14-tms.md#faturas-de-frete) |
| **Compras** | carrinho, dourado | Produtos e serviços, [regras fiscais](05-fiscal.md#regras-fiscais) e formas de pagamento; *Compras*: pedidos de compra, notas fiscais de entrada, importação de XML, notas de compra da manutenção e o submenu *Estoque*; *Financeiro*: contas a pagar; relatórios de compras, de contas a pagar e de pagamentos | [Gerencial](10-gerencial.md) |
| **Financeiro** | carteira, verde | Contas bancárias e formas de pagamento; *Contas*: contas a receber, [consórcios e financiamentos](15-financiamentos.md) e conciliação bancária; *Imobilizado*: [bens financiados e consorciados](15-financiamentos.md#bens-financiados-e-consorciados), cadastro de bens e depreciação; *Monitores*: monitor de cobranças; relatórios, gráficos e o [BI do financeiro](#bi-indicadores) | [Gerencial](10-gerencial.md) |
| **Gestão** | gráfico de barras, rosa | *Painel*: Painel do empresário, Painel da frota e **Dashboards com gráficos** (rentabilidade, BI e gráficos por área); *Relatórios* organizados por tipo em submenus (*Relatórios por módulo*, *Gráficos* e *BI – indicadores*) | [Gestão](#gestao-relatorios-de-todos-os-modulos) |
| **Contabilidade** | calculadora, índigo | Plano de contas, históricos, centros de custo e filiais; lançamentos, fechamentos, imobilizado, consultas, integrações (SPED) e os relatórios e gráficos contábeis | [Contábil](03-contabil.md) |
| **Configurações** | engrenagem, grafite | Centraliza as configurações organizadas por módulo (**Frotas**, **Transporte**, **Faturamento**, **Compras**, **Financeiro**, **Gestão** e **Contabilidade**), além de **Sistema** (parâmetros consolidados, usuários, perfis, conexão, backup, configurações gerais e atualizar sistema), **Relatórios** e **Ajuda** | [Configurações](#modulo-configuracoes) |

Todos os módulos têm, em volta dos seus menus, os menus comuns: **Cadastros** (com clientes, fornecedores, os cadastros do módulo e os **Parâmetros**) e **Ajuda** (com manual, verificação de atualizações e *Sair*). As configurações globais ficam centralizadas no módulo **Configurações**, sem repetir o menu *Configurações* na barra de cada módulo. O cadastro **Transportadoras** fica só no módulo **Frotas** (*Cadastros › Transportadoras*); nos demais módulos a transportadora é só escolhida no alto da tela, e a escolhida continua a mesma ao trocar de módulo.

## Instalação e primeiro acesso

1. Rode o instalador **Setup-VorticisSuiteLogistica**. Ele instala o programa e configura o banco de dados sozinho.
2. Abra o atalho **Vorticis Suite Logística** (menu Iniciar ou área de trabalho) e entre com o seu usuário. A tela de acesso mostra só o nome **Vorticis Suite Logística**: o login vale para os oito módulos.
3. No módulo **Frotas**, cadastre a transportadora em *Cadastros › Transportadoras*. Ela já fica ativa em todos os módulos. Envie também o **logo** da transportadora (aba *Dados cadastrais*, [Logo da empresa](02-cadastros-comuns.md#logo-da-empresa-sai-em-todos-os-relatorios)): ele sai em todos os relatórios em PDF.
4. Escolha a transportadora no alto da tela e siga a ordem dos cadastros do capítulo [Frota](12-frota.md#ordem-dos-cadastros).

O Vorticis Suite Logística é instalado numa pasta própria (*Vorticis Logistica*) e usa o mesmo banco de dados do Vorticis no computador. Quem já tinha o programa com o nome antigo só precisa rodar o instalador novo: ele atualiza a instalação, troca os atalhos e mantém os dados.

## Trocar de módulo

- Clique no ícone ou no nome do módulo na navegação (à esquerda ou no alto, conforme o layout escolhido).
- Ou use o teclado: **Ctrl+1** (Frotas), **Ctrl+2** (Transporte), **Ctrl+3** (Faturamento), **Ctrl+4** (Compras), **Ctrl+5** (Financeiro), **Ctrl+6** (Gestão), **Ctrl+7** (Contabilidade) e **Ctrl+8** (Configurações).
- **Ctrl+K** abre a busca de funções: digite parte do nome (sem acento, ex.: *viagens*, *balancete*) e clique no resultado para ir direto à tela, em qualquer módulo.
- A cor da barra de menus e o ícone grande do módulo, ao fundo da tela, mostram em que módulo você está. As funções abertas de cada módulo continuam abertas quando você vai para outro; um número vermelho no ícone mostra quantas estão abertas.

Os atalhos de teclado de cada módulo continuam valendo dentro dele (ex.: **Ctrl+B** abastecimentos e **Ctrl+P** painel da frota, no Frota; **Ctrl+O** ordens de serviço, no Frotas; **Ctrl+L** lançamento contábil, na Contabilidade). A lista completa fica em *Ajuda › Sobre*.

## Layouts da Suite

**Para que serve:** escolher como a navegação entre os módulos aparece na tela.

**Onde fica:** no botão **Layout** (ícone de quatro quadros), presente em todos os layouts. A escolha fica gravada neste computador.

| Layout | Como é |
|---|---|
| **A – Abas no topo** | Uma aba por módulo no alto da janela, como num navegador; a aba do módulo ativo fica branca, com a cor dele. |
| **B – Barra lateral** (padrão) | Coluna escura à esquerda com o ícone de cada módulo; o módulo ativo fica com o ícone colorido e uma marca ao lado. |
| **C – Árvore com busca** | Painel branco à esquerda com todos os módulos e as suas funções em árvore, e a busca de funções no alto. |
| **D – Painel inicial** | Tela inicial com um cartão por módulo (ícone, descrição, as funções principais e o botão **Abrir módulo**); no alto, **Início** volta ao painel e a lista **Módulo** troca de módulo. |
| **E – Faixa de comando** | Barra escura no alto com os módulos em "pílulas" coloridas e a busca de funções no meio. |

**Como escolher:** clique em **Layout** e escolha um dos cinco cartões (cada um mostra uma prévia do layout). A tela muda na hora.

### Fixar ou ocultar a navegação

A navegação de cada layout pode ficar **recolhida** para deixar mais espaço para as telas:

- **À esquerda (B e C):** recolhida, vira uma faixa fina com as cores dos módulos na beirada esquerda da janela; ela abre quando o mouse se aproxima e recolhe sozinha quando ele sai.
- **No alto (A, D e E):** recolhida, vira uma faixa fina colorida no alto da janela; ela abre quando o mouse chega ao alto e recolhe quando ele sai.
- Para deixá-la **sempre à mostra**, clique em **Fixar** (ícone de alfinete) na própria navegação; para voltar a recolher, clique em **Soltar**. A opção também está no cartão de layouts (*Fixar a navegação deste layout*). A navegação à esquerda e a do alto guardam cada uma a sua escolha.

## Gráficos

**Para que serve:** ver de relance como andam a frota, o transporte, o financeiro e o resultado, mês a mês.

**Onde fica:** *Relatórios › Gráficos* de cada módulo (Frotas, Transporte, Financeiro e Contabilidade) e, todos juntos, em *Painel* e *Relatórios › Gráficos* do módulo **Gestão**:

| Área | Gráfico | O que mostra |
|---|---|---|
| **Frota** | Custos da frota por mês | Combustível, manutenção, despesas de viagem e pedágio, lado a lado em cada mês |
| | Consumo médio por veículo (km/l) | A média de cada veículo pelo tanque cheio, do mais econômico ao menos |
| | Pedágio por veículo | O gasto de pedágio de cada placa |
| **Transporte** | Frete emitido por mês | Total dos CT-e emitidos e o ICMS de cada mês |
| | Entregas no prazo e com atraso | Quantos CT-e foram entregues dentro e fora da previsão, por mês da entrega |
| | Frete por cliente | Os clientes (tomadores) que mais geram frete; os demais somados em *Outros* |
| **Financeiro** | Contas a pagar e a receber por mês | Valor das duplicatas pelo mês de vencimento |
| | Saldo em aberto por mês de vencimento | O que ainda falta receber e pagar |
| **Contabilidade** | Resultado contábil por mês | Lucro (barra para cima) ou prejuízo (barra para baixo) da DRE de cada mês |

**Como usar:** escolha o **Período** (o padrão são os últimos 12 meses) e clique em **Gerar**. Passe o mouse sobre o gráfico para ver os valores de cada mês ou item; ao lado fica a **tabela** com os mesmos números (e o total). Cada cor é sempre a mesma série (a legenda fica em cima); os dados respeitam as permissões do seu perfil.

### BI (indicadores)

**Para que serve:** acompanhar a saúde financeira da transportadora com indicadores prontos, sem montar planilhas.

**Onde fica:** *Relatórios › BI – indicadores* do módulo **Financeiro** e em *Painel* / *Relatórios › BI – indicadores* do módulo **Gestão**.

| Indicador | O que mostra |
|---|---|
| **Fluxo de caixa realizado por mês** | O que foi **recebido** e **pago** de fato em cada mês (as baixas das contas, com juros e multa e sem os descontos) e o **saldo do mês** |
| **Contas em aberto por faixa de atraso** | O saldo a receber e a pagar *a vencer*, vencido *de 1 a 30*, *31 a 60*, *61 a 90* e *acima de 90 dias*, na data final do período (mostra a inadimplência dos clientes e os atrasos com fornecedores) |
| **Projeção de caixa (contas em aberto)** | O que ainda falta receber e pagar, por mês de vencimento, e o **saldo acumulado** mês a mês |
| **Maiores clientes (a receber no período)** | Os 10 clientes com mais contas a receber no período; os demais somados em *Outros* |
| **Maiores fornecedores (a pagar no período)** | Os 10 fornecedores com mais contas a pagar no período |

**Como usar:** igual aos gráficos: escolha o **Período**, clique em **Gerar** e confira os números na tabela ao lado.

## Gestão: relatórios de todos os módulos

**Para que serve:** reunir, num lugar só, os dashboards e os relatórios que o empresário e o gestor acompanham, sem precisar trocar de módulo.

**Onde fica:** módulo **Gestão**:

- **Painel:** *Painel do empresário*, *Painel da frota*, *Dashboard de rentabilidade (BI)*, *Dashboards de BI (gráficos)* (fluxo de caixa, inadimplência, projeção de caixa, maiores clientes e fornecedores) e *Dashboards gráficos por área* (frota, transporte, financeiro e resultado contábil).
- **Relatórios:** organizados por tipo em três submenus: *Relatórios por módulo* (*Frotas*, *Manutenção*, *Transporte*, *Faturamento*, *Compras*, *Financeiro* e *Contabilidade*), *Gráficos* e *BI – indicadores*.

Os relatórios são os mesmos dos outros módulos (mesmos filtros, PDF e Excel) e respeitam as permissões do seu perfil.

## Ligação de cada módulo com a Contabilidade

**Para que serve:** conferir, de dentro de cada módulo, como o que você lança vira contabilidade.

**Onde fica:** aba **Contabilidade** em *Cadastros › Parâmetros* dos módulos Frotas, Transporte, Faturamento, Compras e Financeiro (e também no menu *Amarração* do módulo **Configurações**):

- **Plano de contas**, **Consulta de lançamentos** e **Saldos de contas**: as mesmas telas do módulo Contabilidade, para conferir as contas e os lançamentos gerados (abastecimentos, diárias, ordens de serviço, contratos, notas fiscais, baixas de contas).
- No **Faturamento** e em **Compras**: **Regras de contabilização** e **Contabilizar notas fiscais** (as notas de saída e de entrada viram lançamentos pelas regras da empresa).
- **Contabilização em lote**: aparece quando a empresa usa o tipo de contabilização *Em lote* (*Contabilidade › Cadastros › Parâmetros*); veja [Contabilização em lote](03-contabil.md#contabilizacao-em-lote).

## Parâmetros

**Para que serve:** reunir, numa janela só, os parâmetros das áreas do módulo e as suas preferências de menu.

**Onde fica:** *Cadastros › Parâmetros* de cada módulo. A janela tem uma **aba** para cada área do módulo, a aba **Contabilidade** (nos módulos Frotas, Transporte, Faturamento, Compras e Financeiro — reunindo plano de contas, consulta de lançamentos, saldos, contabilização em lote e, em Faturamento e Compras, regras de contabilização e contabilização de notas fiscais) e a aba **Menus**:

| Módulo | Abas |
|---|---|
| **Frotas** e **Transporte** | Frota: avisos de vencimento, alerta de consumo, limite de autorização das ordens de serviço, fator rodoviário das rotas, valores das diárias e contas da contabilização das diárias. |
| **Faturamento** | Aba Faturamento: contas de clientes e fornecedores, juros, multa, descontos e históricos das baixas; aba CT-e e faturas de frete: os parâmetros da frota e do transporte. |
| **Compras**, **Financeiro** e **Gestão** | Os parâmetros do financeiro e do fiscal usados nas compras e nas contas a pagar e a receber. |
| **Contabilidade** | Regras de lançamento, centros de custo, encerramento e o **Tipo de contabilização** (On-line ou Em lote, veja [Contabilização em lote](03-contabil.md#contabilizacao-em-lote)). |
| **Configurações** | Reúne as abas de parâmetros de todas as áreas (*Frotas e Transporte*, *Faturamento e Fiscal*, *Gerencial e Financeiro* e *Contabilidade*). |
| Todos | **Menus**: escolha dos itens de menu do módulo que você quer ver (veja abaixo). |

**Como usar:** clique na aba, altere os campos e clique em **Salvar** (cada aba salva os seus próprios campos; *Descartar alterações* volta aos valores gravados). Os campos e a gravação são os mesmos de cada módulo, como descrito em [Parâmetros](02-cadastros-comuns.md#parametros).

### Menus: esconder o que você não usa

**Para que serve:** deixar o menu só com o que você usa no dia a dia.

**Como usar:**
1. Abra *Cadastros › Parâmetros* e clique na aba **Menus**. Aparece a lista dos menus e itens, em árvore, com uma caixa de marcação em cada um.
2. **Desmarque** o que não quer ver. Desmarcar um menu esconde também tudo o que está dentro dele; marcar um item mostra de novo o menu que o contém. **Mostrar todos** marca tudo.
3. Clique em **Salvar**. O menu muda na hora.

**O que acontece com o que foi escondido:** o item some do menu e a função fica **bloqueada**: o atalho de teclado e qualquer outra forma de abrir a tela mostram, na barra de situação, o aviso de que a função está oculta nas suas preferências. Para voltar a usá-la, marque o item de novo nesta aba.

**Itens essenciais:** *Parâmetros*, *Sair (trocar de usuário)* e todo o menu *Ajuda* (e os menus que os contêm) não podem ser desmarcados.

**Cada usuário escolhe o seu.** Quem é administrador vê a opção **Aplicar para todos os usuários**: ao salvar com ela marcada, os itens desmarcados ficam escondidos para todos (os outros usuários não conseguem mostrá-los de novo; aparecem como *oculto pelo administrador*). Sem a opção marcada, a escolha vale só para você.

## Central operacional

**Onde fica:** módulo **Configurações** › *Emissão e integrações › Central operacional (Pneus, BI, Acertos, Bancário e Alertas)*. Reúne em abas seis painéis complementares da transportadora:

- **Rentabilidade (BI):** cruza as receitas de fretes (CT-e e viagens) contra combustível, manutenção, pedágio/diárias e CIOT no período, mostrando a margem líquida por veículo e por cliente (tomador).
- **Pneus:** cadastro por número de fogo, marca, medida, valor de aquisição e sulco (mm), com controle de instalação, rodízio, recapagem, custo por km e alerta de desgaste.
- **Consumo (km/L):** média de consumo e custo por km de cada veículo no período, destacando desvios abaixo de 80% da média da frota.
- **Acertos de Motorista:** fechamento de comissão sobre fretes, diárias, despesas reembolsáveis e adiantamentos do motorista no período.
- **Bancário (CNAB / Pix / OFX):** configuração da conta bancária e chave Pix da empresa, geração de remessa **CNAB 240** e **CNAB 400** das duplicatas a receber em aberto, geração de **Pix Copia e Cola (BR Code EMV)** e importação de extrato **OFX ou CSV** com conciliação automática.
- **Alertas, SMTP e Backup:** configuração do servidor **SMTP** (para envio de DANFE/XML por e-mail), política de **backup automático** com retenção e **sincronização DistDFe**, além da **Central de Alertas de Vencimento** (certificados digitais, CNH de motoristas e documentos de veículos/ANTT/seguros).

## Módulo Configurações

O módulo **Configurações** centraliza as configurações de todos os módulos, organizadas em menus correspondentes a cada área (sem menu *Cadastros* nem menu *Configurações* repetido na barra, mantendo os cadastros operacionais dentro de cada módulo):

- **Frotas:** *Parâmetros de frota e manutenção*, *Layouts de arquivo de pedágio* e *Central operacional (Pneus, Consumo e Acertos)*.
- **Transporte:** *Parâmetros de transporte*, *Parâmetros de emissão (CT-e e MDF-e)* e *Certificados digitais*.
- **Faturamento:** *Parâmetros de faturamento e fiscal*, *Parâmetros de emissão (NF-e, NFS-e e CT-e)*, *Certificados digitais*, *Regras fiscais (CFOP)*, *Regras de contabilização*, *Contabilizar notas fiscais* e *Contas dos tributos (provisões)*.
- **Compras:** *Parâmetros de compras e estoque*, *Regras fiscais (CFOP)* e *Regras de contabilização*.
- **Financeiro:** *Parâmetros financeiros* e *Central operacional (Bancário CNAB, Pix e OFX)*.
- **Gestão:** *Parâmetros gerenciais*, *Central operacional (BI e Alertas)* e *Integração por API*.
- **Contabilidade:** *Parâmetros contábeis*, *Plano de contas* e *Contabilização em lote*.
- **Sistema:** *Parâmetros consolidados e menus*, *Usuários*, *Perfis de acesso*, *Conexão com o banco de dados*, *Backup e restauração*, *Configurações gerais* e *Atualizar sistema*.
- **Relatórios:** *Relatórios customizados por módulo*, *Consulta de lançamentos* e *Saldos de contas* para conferência das amarrações.
- **Ajuda:** manual, verificação de atualizações, licença, sobre e *Sair*.

## Manutenção em lote de notas fiscais

**Onde fica:** módulo **Compras** › *Utilitários › Manutenção em lote de notas fiscais (zerar bases e tributos)*.

1. Filtre por período, operação (*Entradas*, *Saídas* ou *Todas*) e fornecedor/número, e clique em **Consultar**.
2. Marque **Selecionar todas as notas listadas** ou escolha manualmente as notas na grade.
3. Selecione quais tributos/bases deseja zerar (**ICMS**, **ICMS-ST**, **IPI**, **PIS**, **COFINS**, **ISS**, **Retenções**), marque **Recalcular vl. contábil** se necessário ou informe **CFOP** / **CST** em lote.
4. Clique em **Aplicar manutenção nas selecionadas** e confirme.

## Relatórios customizados por módulo

**Onde fica:** módulo **Configurações** › *Relatórios › Relatórios customizados por módulo*.

1. Escolha o **Módulo** (*Frotas*, *Transporte*, *Faturamento*, *Compras*, *Financeiro*, *Gestão* ou *Contabilidade*) e a **Fonte de dados**.
2. Informe o **Nome do relatório**, marque as **colunas** desejadas e clique em **Salvar modelo** para reutilizar sempre que precisar.
3. Informe o período e clique em **Gerar relatório**; depois exporte para **PDF**, **Excel (.xlsx)** ou **CSV**.

## Layouts de importação de planilhas

**Onde fica:** menu **Integrações** › *Layouts de importação de planilhas* em todos os módulos operacionais (**Frotas**, **Transporte**, **Faturamento**, **Compras**, **Financeiro**, **Gestão** e **Contabilidade**).

1. Selecione o **Destino** (cada módulo traz as variáveis sugeridas pelo sistema para suas entidades).
2. Marque as variáveis que farão parte da planilha, renomeie os cabeçalhos se desejar, ajuste a ordem (**▲ Subir** / **▼ Descer**) ou adicione colunas extras, e clique em **Salvar layout**.
3. Clique em **Exportar modelo Excel (.xlsx)** ou **Exportar modelo CSV (.csv)** para gerar a planilha pronta para preenchimento.
4. Após alimentar a planilha com os dados, clique em **Escolher planilha (.xlsx / .csv)...**, confira a prévia e clique em **Importar dados**.

## Central de amarração contábil

**Onde fica:** módulo **Configurações** › *Contabilidade › Central de amarração contábil*.

1. Escolha o **Módulo** (*Compras*, *Faturamento*, *Transporte*, *Financeiro*, *Frotas* ou *Imobilizado*) e o **Evento operacional** (ex.: *Nota fiscal de entrada*, *Abastecimento de veículo*, *Baixa de Contas a Pagar*).
2. Informe opcionalmente um **Filtro** (ex.: CFOP `1102` ou tipo de despesa), as contas analíticas de **Débito** e **Crédito**, o **Histórico padrão** (com marcadores `{DOCUMENTO}`, `{PARTICIPANTE}`, `{VEICULO}`, `{DATA}`), o **Modo de integração** (*Em lote* ou *On-line*) e se deve atribuir automaticamente o **Centro de Custo do Veículo/Frota**.
3. Use o **Simulador de resolução contábil** na própria tela para testar qual regra vence na hierarquia e conferir a partida `D / C` gerada.

## Conferência e contabilização de documentos

**Onde fica:** módulo **Compras** › *Utilitários › Conferência e contabilização de documentos*.

1. Filtre por período, fornecedor/número e situação (*Todos*, *Somente pendentes* ou *Somente contabilizadas*) e clique em **Consultar**.
2. Os documentos aparecem diferenciados por cor: **verde** para contabilizados e **amarelo** para pendentes de contabilização.
3. Para os pendentes, informe **Conta Débito** e/ou **Conta Crédito** e clique em **Aplicar conta (individual / lote)**, depois em **Contabilizar selecionadas**.

## Configuração inicial obrigatória

Na primeira instalação do sistema (empresa nova sem configuração concluída), o assistente de **Configuração inicial** é exibido automaticamente ao administrador para definir módulos ativos, centros de custo, máscaras contábeis, amarração de centro de custos por frota e otimização do banco de dados (`ANALYZE`). Você pode reabrir esse assistente a qualquer momento em **Configurações › Sistema › Assistente de configuração inicial**.

## Quem pode usar cada área

As permissões são as dos perfis de acesso (módulo **Configurações** › *Sistema › Usuários* e *Perfis de acesso*): cada tela continua exigindo a função da sua área (ex.: Frota › Manutenção, Financeiro › Contas a pagar, Contábil › Lançamentos). Assim, o motorista-chefe pode trabalhar só no módulo Frotas, o comprador só em Compras e o financeiro só no módulo Financeiro, no mesmo programa; os módulos sem nenhuma função liberada mostram as telas bloqueadas.

## O que vem a seguir

- **Transmissão à SEFAZ:** CT-e e MDF-e autorizados direto pelo programa (DACTE e DAMDFE, cancelamento, carta de correção e encerramento) e NFS-e pelo Padrão Nacional. Hoje o [TMS](14-tms.md) registra a chave de acesso do documento autorizado no seu emissor.
- **Integração com outros sistemas:** já disponível, veja [Integração por API](16-api.md).
- **Integração contábil do TMS:** as faturas de frete e o ICMS dos conhecimentos virando lançamentos contábeis; as notas de compra da manutenção virando conta a pagar e despesa do veículo.
