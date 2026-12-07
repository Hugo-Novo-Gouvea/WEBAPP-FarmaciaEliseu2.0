# Decisões e pendências

Resumo do que já foi decidido com o cliente (não reabrir sem ele pedir) e do
que ficou em aberto. O histórico detalhado, dia a dia, está no git
(`plan/plan.txt` até o commit `8cadaaf`).

## Decisões

**Estrutura do banco é intocável.** Em setembro/2026 a baixa item a item foi
construída em cima de `itens_por_movimento.data_pagamento_item`, coluna que
existia só na cópia de desenvolvimento. No cliente, Vender, Contas a Receber,
detalhe da venda e cupom quebraram. O cliente não pode alterar a estrutura, então
a funcionalidade foi refeita com as colunas que existem. Por isso o teste
precisa ser feito no `farmaciaEliseu2`.

**Baixa de fiado no nível da venda + "Resto de Conta".** Consequência direta do
item acima, e é como o sistema antigo trabalhava (mais de 1.400 itens "RESTO
DE CONTA" no banco do cliente). A tela continua mostrando item por item para o operador
escolher. A baixa é atômica (`UPDATE ... WHERE data_pagamento IS NULL`): se
duas pessoas derem baixa na mesma venda ao mesmo tempo, a segunda recebe erro em
vez de duplicar.

**Desconto só em %, por item, dentro do fluxo de lançamento**
(produto → Enter → quantidade → Enter → desconto → Enter). Já existiu desconto
geral da venda e desconto em R$; o cliente pediu para tirar os dois.

**Sem login.** O funcionário é escolhido na venda; o cliente aceita o risco de
alguém escolher o nome de outro.

**Impressão: cupom ESC/POS + agente local gratuito.** O QZ Tray foi descartado
porque a impressão silenciosa exige certificado pago. O backend gera os bytes,
e o `print-agent` de cada PC envia para a impressora padrão do Windows.

**"Informar valor" é a única chave que esconde dinheiro no cupom.** O sistema
antigo trocava os valores por "APRAZO" em venda fiada. O cliente reclamou que
marcava "Sim" e o valor não saía, e a regra foi removida.

**DOC aleatório de 6 dígitos**, igual ao sistema antigo (que nunca foi
sequencial nem único).

**Padrões da tela de venda**: abre em "Marcar", "Informar valor = Não" e sem
cliente selecionado (cliente pré-preenchido levava a lançar no cliente
errado).

**Cobrança é só consulta.** Não marca pagamento, não imprime, não cancela.

**Contas a Receber começa pelo cliente** e lista todos os itens dele sem
paginação (o maior devedor do banco real tem ~130 itens).

**Busca de produto por nome**: até 200 resultados, todas as palavras precisam
aparecer, em qualquer ordem. Antes cortava em 20, e remédios comuns têm de
50 a 100+ apresentações. Ordem (decidida em 07/12/2026): primeiro o que
começa com o termo inteiro, depois o que começa com qualquer uma das palavras,
depois o que tem a palavra no meio do nome, e por fim o resto, cada grupo em
ordem alfabética. Antes era só alfabética: "dipirona sodica" trazia primeiro
"BUTILB DE ESCOPOLAMINA+DIPIRONA SODICA" (preço 0), e em "sabonete" só 98 dos
590 produtos que começam com SABONETE entravam nos 200. A mesma ordem vale na
busca da tela de Produtos. Custo: igual em buscas normais; termos de 1 ou 2
letras ficam ~0,3 s mais lentos na tela de Produtos.

**Busca de produto ignora acento e apóstrofo** ("dipirona sódica" = "dipirona
sodica", "johnson's" = "JOHNSONS"). O termo é limpo no C# (`BuscaTexto`) e a
descrição no PostgreSQL com `translate()`, que é nativo. A extensão `unaccent`
não foi usada porque instalá-la seria mudar a estrutura do banco. Custo
medido: a busca do PDV passou de ~30 ms para ~170 ms na máquina de
desenvolvimento.

**Cliente avulso não compra em "Marcar"** (decidido em 06/12/2026). A tela de
venda troca para Dinheiro ao escolher o avulso, e o servidor recusa a venda
fiada. No Contas a Receber, o avulso só pode quitar vendas inteiras: "Resto de
Conta" (que criaria dívida nova para ele) fica bloqueado. As 64 vendas em
aberto que já existiam no avulso (R$ 5.801,93) continuam lá.

**Tela de Produtos paginada no servidor** (`GET /api/produtos?page&pageSize&search`),
25 por página, busca por descrição ou código de barras. Clientes e
Funcionários continuam carregando tudo (são poucos).

**Baixa de fiado imprime um comprovante único** (decidido em 06/12/2026, depois
de um erro no cliente). Antes, a baixa de várias vendas imprimia o cupom de
uma só (a mais recente): o cliente deu baixa numa conta de R$ 490 + um
remédio, o cupom mostrou só o remédio, foi cobrado só o remédio e as duas
vendas ficaram como pagas. Agora sai `GET /api/movimentos/comprovante-pagamento`
com todas as vendas fechadas, total, valor pago e o que fica devendo. Os
valores são lidos do banco, não da tela.

**Produção**: o backend serve também a tela (um serviço só, porta 5080). O agente
de impressão roda como serviço em cada PC com impressora (porta 9123). Há
backup diário do banco às 23:30. O pacote é self-contained: o servidor não
precisa de .NET nem Node. Resposta comprimida com gzip nível "Fastest", porque o
servidor é fraco e o gzip comprimiu melhor que o brotli nesse nível (medido).

## Pendências conhecidas

- **Fechamento de Caixa não bate com o dinheiro da gaveta quando há resto de
  conta**: a venda é fechada pelo valor cheio e o saldo volta como venda nova.
  No teste de 15/11, três acertos que trouxeram R$ 177,85 apareceram como
  R$ 218,71 em "recebido de dívidas antigas", e os R$ 40,86 de resto entraram
  também em "vendas no dia" e "ficou pendente". É o mesmo comportamento do
  sistema antigo; dá para descontar os restos do dia, se o cliente quiser.
- **Nome do produto é cortado em 26 letras na nota** (bobina de 40
  colunas, mesmo layout do sistema antigo). Nomes longos do cadastro saem
  incompletos; daria para quebrar em duas linhas.
- **Data sentinela `1901-01-01`**: decidir se essas vendas contam como em
  aberto. Hoje não contam.
- **Bundle do front em um arquivo só** (~670 KB). Dividir por tela melhoraria a
  primeira carga.
- **`Microsoft.OpenApi` 2.0.0** tem vulnerabilidade conhecida (aviso NU1903 no
  build). Baixo risco aqui (rede interna, sem login), mas vale atualizar.
- **Campos de valor dependem do idioma do navegador.** Em Chrome/Edge em
  português, "12,50" vira 12,50. Num navegador em inglês, o campo numérico
  ignora a vírgula e "12,50" vira **1.250,00** sem aviso (medido em 06/12).
  Vale para valor do item avulso, preço na edição do item, "quanto foi
  pago" no Resto de Conta e preços no cadastro de Produtos. Em qualquer
  idioma, digitar com ponto de milhar ("1.250,00") vira **1,25** (medido em
  07/12). Conferir o idioma do Chrome em cada PC ou trocar esses campos por
  texto que aceite vírgula.
- **5.721 produtos têm preço de venda 0** no cadastro. Lidos no PDV, entram
  na venda por R$ 0,00 sem aviso.
- **Vendas feitas por este sistema antes de 20/10/2026 têm DOC = 0.**
- **O git tem um zip de ~96 MB no histórico** (`PARA-O-PENDRIVE.zip`, commit
  `065a025`). Hoje está no `.gitignore`, mas continua ocupando espaço no
  repositório. Removê-lo exige reescrever o histórico.
- Não há testes automatizados versionados.
