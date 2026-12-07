import { movimentosApi } from '../api/movimentos'
import { imprimirViaAgente } from './agente'
import { getErrorMessage } from '../utils/errors'

export async function perguntarEImprimir(
  origem: number | (() => Promise<string>),
  informarValor = true,
): Promise<void> {
  const gerarCupom =
    typeof origem === 'number' ? () => movimentosApi.getCupom(origem, informarValor) : origem

  let querImprimir = window.confirm('Deseja imprimir o cupom?')

  while (querImprimir) {
    let base64: string
    try {
      base64 = await gerarCupom()
    } catch (err) {
      window.alert(getErrorMessage(err, 'Não foi possível gerar o cupom desta venda.'))
      return
    }

    try {
      await imprimirViaAgente(base64)
    } catch (err) {
      const mensagem = err instanceof Error ? err.message : 'Não foi possível imprimir.'
      window.alert(mensagem)
      return
    }

    querImprimir = window.confirm('Deseja imprimir o cupom novamente?')
  }
}
