const AGENTE_URL = 'http://localhost:9123'

export async function imprimirViaAgente(base64: string): Promise<void> {
  let resposta: Response
  try {
    resposta = await fetch(`${AGENTE_URL}/imprimir`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ base64 }),
    })
  } catch {
    throw new Error(
      'Não foi possível conectar a impressora. Verifique se o serviço está sendo executado',
    )
  }

  if (!resposta.ok) {
    const corpo = await resposta.json().catch(() => null)
    const mensagem = corpo?.erro || corpo?.detail || corpo?.title
    throw new Error(mensagem || 'Falha ao imprimir.')
  }
}
