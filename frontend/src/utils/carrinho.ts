import type { ItemCarrinho } from '../types/Venda'

export function limitarPercentual(valor: number): number {
  if (!Number.isFinite(valor)) return 0
  return Math.min(100, Math.max(0, valor))
}

export function calcularBrutoItem(item: ItemCarrinho): number {
  return item.quantidade * item.precoUnitario
}

export function calcularDescontoItem(item: ItemCarrinho): number {
  return calcularBrutoItem(item) * (limitarPercentual(item.descontoPercentual) / 100)
}

export function calcularTotalItem(item: ItemCarrinho): number {
  return calcularBrutoItem(item) - calcularDescontoItem(item)
}
