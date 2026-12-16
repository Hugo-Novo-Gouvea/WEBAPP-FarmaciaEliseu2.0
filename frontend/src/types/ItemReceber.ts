export interface ItemPendente {
  ipmId: number
  movimentosId: number
  codigoMovimento: number | null
  clientesId: number | null
  clientesNome: string | null
  produtosDescricao: string | null
  produtosCodigoProduto: string | null
  quantidade: number | null
  precoTotalDiaVenda: number | null
  dataVenda: string | null
}

export interface QuitarItensInput {
  ipmIds: number[]
  valorPago: number
  funcionariosId?: number | null
  manterItensEmAberto?: boolean
}

export interface QuitarItensResult {
  vendasFechadas: number
  valorTotalDasVendas: number
  valorPago: number
  valorRestante: number
  novoMovimentoId: number | null
  movimentosPagos: number[]
  movimentosEmAberto: number[]
}
