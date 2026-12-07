export const formatMoney = (value: number | string | null | undefined) =>
  value === null || value === undefined || value === ''
    ? ''
    : `R$ ${Number(value).toLocaleString('pt-BR', {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      })}`

export const formatDateTime = (value: string | null | undefined) =>
  value ? new Date(value).toLocaleString('pt-BR') : ''

export const diasEmAberto = (dataVenda: string | null | undefined) => {
  if (!dataVenda) return null
  const diffMs = Date.now() - new Date(dataVenda).getTime()
  return Math.max(0, Math.floor(diffMs / (1000 * 60 * 60 * 24)))
}

export const emCentavos = (v: number) => Math.round(v * 100) / 100
