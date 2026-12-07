import { useEffect, useState } from 'react'
import {
  Alert,
  Autocomplete,
  Box,
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControl,
  InputLabel,
  MenuItem,
  Paper,
  Select,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Typography,
} from '@mui/material'
import CheckCircleIcon from '@mui/icons-material/CheckCircle'
import ReceiptLongIcon from '@mui/icons-material/ReceiptLong'
import { itensReceberApi } from '../api/itensReceber'
import { clientesApi } from '../api/clientes'
import { funcionariosApi } from '../api/funcionarios'
import { movimentosApi } from '../api/movimentos'
import type { ItemPendente } from '../types/ItemReceber'
import type { Cliente } from '../types/Cliente'
import type { Funcionario } from '../types/Funcionario'
import { emCentavos, formatDateTime, formatMoney } from '../utils/format'
import { getErrorMessage } from '../utils/errors'
import { perguntarEImprimir } from '../printing/perguntarEImprimir'

const CLIENTE_AVULSO_ID = 1

export function ContasAReceberPage() {
  const [clientes, setClientes] = useState<Cliente[]>([])
  const [cliente, setCliente] = useState<Cliente | null>(null)

  const [items, setItems] = useState<ItemPendente[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [sucesso, setSucesso] = useState<string | null>(null)

  const [selecionados, setSelecionados] = useState<Set<number>>(new Set())
  const [processando, setProcessando] = useState(false)

  const [restoAberto, setRestoAberto] = useState(false)
  const [funcionarios, setFuncionarios] = useState<Funcionario[]>([])
  const [funcionarioId, setFuncionarioId] = useState<number | ''>('')
  const [valorPagoInput, setValorPagoInput] = useState('')

  useEffect(() => {
    clientesApi.getAll().then(setClientes)
    funcionariosApi.getAll().then(setFuncionarios)
  }, [])

  const carregar = () => {
    if (!cliente) {
      setItems([])
      setTotalCount(0)
      return
    }
    setLoading(true)
    itensReceberApi
      .getAll({ page: 1, pageSize: 200, clientesId: cliente.clientesId })
      .then((result) => {
        setItems(result.items)
        setTotalCount(result.totalCount)
        setError(null)
      })
      .catch((err) => setError(getErrorMessage(err, 'Não foi possível carregar os itens em aberto.')))
      .finally(() => setLoading(false))
  }

  useEffect(() => {
    setSelecionados(new Set())
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cliente])

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(carregar, [cliente])

  const itensSelecionados = items.filter((item) => selecionados.has(item.ipmId))
  const totalSelecionado = emCentavos(itensSelecionados.reduce((soma, item) => soma + (item.precoTotalDiaVenda ?? 0), 0))
  const totalDaPagina = emCentavos(items.reduce((soma, item) => soma + (item.precoTotalDiaVenda ?? 0), 0))

  const vendasEnvolvidas = new Set(itensSelecionados.map((item) => item.movimentosId))
  const totalDasVendas = emCentavos(
    items
      .filter((item) => vendasEnvolvidas.has(item.movimentosId))
      .reduce((soma, item) => soma + (item.precoTotalDiaVenda ?? 0), 0),
  )
  const viraRestoDeConta = emCentavos(Math.max(totalDasVendas - totalSelecionado, 0))
  const ehAvulso = cliente?.clientesId === CLIENTE_AVULSO_ID
  const avulsoFicariaDevendo = ehAvulso && viraRestoDeConta > 0

  const alternarSelecao = (item: ItemPendente) => {
    setSelecionados((prev) => {
      const novo = new Set(prev)
      if (novo.has(item.ipmId)) {
        novo.delete(item.ipmId)
      } else {
        novo.add(item.ipmId)
      }
      return novo
    })
  }

  const alternarTodos = () => {
    setSelecionados((prev) =>
      prev.size === items.length ? new Set() : new Set(items.map((item) => item.ipmId)),
    )
  }

  const imprimirComprovante = async (novoMovimentoId: number | null, vendasFechadas: number[]) => {
    if (vendasFechadas.length === 0) return
    await perguntarEImprimir(() => movimentosApi.getComprovantePagamento(vendasFechadas, novoMovimentoId))
  }

  const abaterSelecionados = async () => {
    if (selecionados.size === 0) return
    if (avulsoFicariaDevendo) {
      setError('Cliente avulso não pode ficar devendo: marque todos os itens das vendas envolvidas.')
      return
    }
    if (viraRestoDeConta > 0 && !funcionarioId) {
      setError('Selecione o funcionário responsável (acima) — vai ser criada uma venda de "Resto de Conta".')
      return
    }

    const resumo =
      viraRestoDeConta > 0
        ? `O cliente paga ${formatMoney(totalSelecionado)}.\n\n` +
          `${vendasEnvolvidas.size} venda(s) envolvida(s), somando ${formatMoney(totalDasVendas)}.\n` +
          `Elas serão fechadas e ${formatMoney(viraRestoDeConta)} virará uma venda nova de "Resto de Conta".\n\nConfirma?`
        : `O cliente paga ${formatMoney(totalSelecionado)}, quitando ${vendasEnvolvidas.size} venda(s) por completo.\n\nConfirma?`

    if (!window.confirm(resumo)) return

    setProcessando(true)
    try {
      const resultado = await itensReceberApi.quitar({
        ipmIds: Array.from(selecionados),
        valorPago: totalSelecionado,
        funcionariosId: funcionarioId || null,
      })
      setSucesso(
        resultado.novoMovimentoId
          ? `${resultado.vendasFechadas} venda(s) fechada(s). Restante de ${formatMoney(resultado.valorRestante)} lançado como "Resto de Conta" (movimento #${resultado.novoMovimentoId}).`
          : `${resultado.vendasFechadas} venda(s) quitada(s) com sucesso.`,
      )
      const vendasFechadasIds = Array.from(vendasEnvolvidas)
      setSelecionados(new Set())
      carregar()
      await imprimirComprovante(resultado.novoMovimentoId, vendasFechadasIds)
    } catch (err) {
      setError(getErrorMessage(err, 'Não foi possível dar baixa.'))
      carregar()
    } finally {
      setProcessando(false)
    }
  }

  const abrirRestoDeConta = () => {
    if (selecionados.size === 0) return
    setValorPagoInput(totalSelecionado.toFixed(2))
    setRestoAberto(true)
  }

  const confirmarRestoDeConta = async () => {
    const valorPago = Number(valorPagoInput)
    if (!valorPago || valorPago <= 0) {
      setError('Informe quanto foi pago.')
      return
    }
    if (valorPago > totalDasVendas) {
      setError('O valor pago não pode ser maior que o total das vendas envolvidas.')
      return
    }
    if (valorPago < totalDasVendas && !funcionarioId) {
      setError('Selecione o funcionário responsável pela venda de "Resto de Conta".')
      return
    }

    setProcessando(true)
    try {
      const resultado = await itensReceberApi.quitar({
        ipmIds: Array.from(selecionados),
        valorPago,
        funcionariosId: funcionarioId || null,
      })
      setRestoAberto(false)
      const vendasFechadasIds = Array.from(vendasEnvolvidas)
      setSelecionados(new Set())
      carregar()
      await imprimirComprovante(resultado.novoMovimentoId, vendasFechadasIds)
      if (resultado.novoMovimentoId) {
        setSucesso(
          `${resultado.vendasFechadas} venda(s) fechada(s). Restante de ${formatMoney(resultado.valorRestante)} lançado como "Resto de Conta" (movimento #${resultado.novoMovimentoId}).`,
        )
      } else {
        setSucesso(`${resultado.vendasFechadas} venda(s) quitada(s) — o valor pago cobriu tudo.`)
      }
    } catch (err) {
      setError(getErrorMessage(err, 'Não foi possível processar o resto de conta.'))
      carregar()
    } finally {
      setProcessando(false)
    }
  }

  return (
    <Box>
      <Typography variant="h5" sx={{ mb: 2 }}>
        Contas a Receber
      </Typography>

      <Paper sx={{ p: 2, mb: 2, display: 'flex', gap: 2, flexWrap: 'wrap', alignItems: 'flex-start' }}>
        <Box sx={{ flex: '2 1 320px', minWidth: 0 }}>
        <Typography variant="subtitle2" sx={{ mb: 1 }}>
          Cliente
        </Typography>
        <Autocomplete
          options={clientes}
          getOptionLabel={(c) => c.nome ?? ''}
          isOptionEqualToValue={(a, b) => a.clientesId === b.clientesId}
          value={cliente}
          onChange={(_, valor) => setCliente(valor)}
          renderInput={(params) => <TextField {...params} placeholder="Informe o nome do cliente..." />}
          size="small"
        />
        </Box>
        <Box sx={{ flex: '1 1 220px', minWidth: 0 }}>
          <Typography variant="subtitle2" sx={{ mb: 1 }}>
            Funcionário
          </Typography>
          <FormControl fullWidth size="small">
            <InputLabel id="cr-funcionario-label">Funcionário</InputLabel>
            <Select
              labelId="cr-funcionario-label"
              label="Funcionário"
              value={funcionarioId}
              onChange={(e) => setFuncionarioId(e.target.value as number)}
            >
              {funcionarios.map((f) => (
                <MenuItem key={f.funcionariosId} value={f.funcionariosId}>
                  {f.nome}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
        </Box>
      </Paper>

      {error && (
        <Alert severity="error" sx={{ mb: 2 }} onClose={() => setError(null)}>
          {error}
        </Alert>
      )}
      {sucesso && (
        <Alert severity="success" sx={{ mb: 2 }} onClose={() => setSucesso(null)}>
          {sucesso}
        </Alert>
      )}

      {!cliente && (
        <Alert severity="info">
          Informe o nome do cliente acima para ver os itens em aberto dele.
        </Alert>
      )}

      {cliente && (
        <>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
            {loading
              ? 'Carregando itens em aberto...'
              : `${totalCount} item(ns) em aberto · total ${formatMoney(totalDaPagina)}`}
          </Typography>

          <TableContainer component={Paper}>
            <Table size="small" sx={{ minWidth: 720 }}>
              <TableHead>
                <TableRow>
                  <TableCell padding="checkbox">
                    <Checkbox
                      checked={items.length > 0 && selecionados.size === items.length}
                      indeterminate={selecionados.size > 0 && selecionados.size < items.length}
                      onChange={alternarTodos}
                      disabled={items.length === 0}
                      slotProps={{ input: { 'aria-label': 'selecionar todos' } }}
                    />
                  </TableCell>
                  <TableCell>Movimento</TableCell>
                  <TableCell>Produto</TableCell>
                  <TableCell align="right">Qtd.</TableCell>
                  <TableCell align="right">Valor</TableCell>
                  <TableCell>Data da Venda</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {!loading &&
                  items.map((item) => (
                    <TableRow
                      key={item.ipmId}
                      hover
                      selected={selecionados.has(item.ipmId)}
                      onClick={() => alternarSelecao(item)}
                      sx={{ cursor: 'pointer' }}
                    >
                      <TableCell padding="checkbox">
                        <Checkbox checked={selecionados.has(item.ipmId)} />
                      </TableCell>
                      <TableCell>{item.codigoMovimento ?? item.movimentosId}</TableCell>
                      <TableCell>{item.produtosDescricao}</TableCell>
                      <TableCell align="right">{item.quantidade}</TableCell>
                      <TableCell align="right">{formatMoney(item.precoTotalDiaVenda)}</TableCell>
                      <TableCell>{formatDateTime(item.dataVenda)}</TableCell>
                    </TableRow>
                  ))}
                {loading && (
                  <TableRow>
                    <TableCell colSpan={6} align="center">
                      Carregando...
                    </TableCell>
                  </TableRow>
                )}
                {!loading && items.length === 0 && (
                  <TableRow>
                    <TableCell colSpan={6} align="center">
                      Nenhum item em aberto para este cliente.
                    </TableCell>
                  </TableRow>
                )}
              </TableBody>
            </Table>
          </TableContainer>

          <Box
            sx={{
              display: 'flex',
              justifyContent: 'flex-end',
              alignItems: 'center',
              gap: 3,
              mt: 2,
              flexWrap: 'wrap',
            }}
          >
            <Box sx={{ mr: 'auto' }}>
              <Typography variant="body2" color="text.secondary">
                {selecionados.size} item(ns) selecionado(s)
                {vendasEnvolvidas.size > 0 &&
                  ` · ${vendasEnvolvidas.size} venda(s) envolvida(s), total ${formatMoney(totalDasVendas)}`}
              </Typography>
              {avulsoFicariaDevendo ? (
                <Typography variant="body2" color="warning.main">
                  Cliente avulso não pode ficar devendo: marque todos os itens das vendas envolvidas.
                </Typography>
              ) : (
                viraRestoDeConta > 0 && (
                  <Typography variant="body2" color="warning.main">
                    {formatMoney(viraRestoDeConta)} vira uma venda nova de "Resto de Conta"
                  </Typography>
                )
              )}
            </Box>
            <Typography variant="h6">Valor: {formatMoney(totalSelecionado)}</Typography>
            <Button
              variant="outlined"
              startIcon={<ReceiptLongIcon />}
              onClick={abrirRestoDeConta}
              disabled={selecionados.size === 0 || processando || ehAvulso}
            >
              Resto de Conta
            </Button>
            <Button
              variant="contained"
              startIcon={<CheckCircleIcon />}
              onClick={abaterSelecionados}
              disabled={selecionados.size === 0 || processando || avulsoFicariaDevendo}
            >
              Dar Baixa
            </Button>
          </Box>
        </>
      )}

      <Dialog open={restoAberto} onClose={() => setRestoAberto(false)} fullWidth maxWidth="xs">
        <DialogTitle>Resto de Conta</DialogTitle>
        <DialogContent sx={{ display: 'flex', flexDirection: 'column', gap: 2, mt: 1 }}>
          <Typography variant="body2" color="text.secondary">
            {vendasEnvolvidas.size} venda(s) envolvida(s), somando{' '}
            <strong>{formatMoney(totalDasVendas)}</strong>
          </Typography>
          <TextField
            label="Quanto foi pago?"
            type="number"
            value={valorPagoInput}
            onChange={(e) => setValorPagoInput(e.target.value)}
            autoFocus
            fullWidth
          />
          <FormControl fullWidth size="small">
            <InputLabel id="resto-funcionario-label">Funcionário</InputLabel>
            <Select
              labelId="resto-funcionario-label"
              label="Funcionário"
              value={funcionarioId}
              onChange={(e) => setFuncionarioId(e.target.value as number)}
            >
              {funcionarios.map((f) => (
                <MenuItem key={f.funcionariosId} value={f.funcionariosId}>
                  {f.nome}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
          {Number(valorPagoInput) > 0 && Number(valorPagoInput) < totalDasVendas && (
            <Typography variant="body2" color="text.secondary">
              Restante a lançar como "Resto de Conta":{' '}
              <strong>{formatMoney(totalDasVendas - Number(valorPagoInput))}</strong>
            </Typography>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setRestoAberto(false)}>Cancelar</Button>
          <Button variant="contained" onClick={confirmarRestoDeConta} disabled={processando}>
            Confirmar
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
