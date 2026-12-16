using FarmaciaEliseu.Api.Data;
using FarmaciaEliseu.Api.DTOs;
using FarmaciaEliseu.Api.Models;
using FarmaciaEliseu.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FarmaciaEliseu.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ItensReceberController : ControllerBase
{
    private const int ProdutoAvulsoId = 1;
    private const int ClienteAvulsoId = 1;

    private readonly FarmaciaContext _context;

    public ItensReceberController(FarmaciaContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ItemPendenteDto>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] int? clientesId = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query =
            (from item in _context.ItensPorMovimento
             join mov in _context.Movimentos on item.MovimentosId equals mov.MovimentosId
             where mov.DataPagamento == null
             select new { item, mov }).AsNoTracking();

        if (clientesId is not null)
        {
            query = query.Where(x => x.mov.ClientesId == clientesId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x =>
                (x.mov.ClientesNome != null && EF.Functions.ILike(x.mov.ClientesNome, $"%{term}%")) ||
                (x.item.ProdutosDescricao != null && EF.Functions.ILike(x.item.ProdutosDescricao, $"%{term}%")));
        }

        var totalCount = await query.CountAsync();
        var pagina = await query
            .OrderByDescending(x => x.mov.DataVenda)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var itens = pagina.Select(x => new ItemPendenteDto(
            x.item.IpmId, x.mov.MovimentosId, x.mov.CodigoMovimento, x.mov.ClientesId, x.mov.ClientesNome,
            x.item.ProdutosDescricao, x.item.ProdutosCodigoProduto, x.item.Quantidade,
            x.item.PrecoTotalDiaVenda, x.mov.DataVenda));

        return Ok(new PagedResult<ItemPendenteDto>(itens, totalCount));
    }

    [HttpPost("quitar")]
    public async Task<ActionResult<QuitarItensResultDto>> Quitar(QuitarItensInputDto dto)
    {
        if (dto.IpmIds is null || dto.IpmIds.Count == 0)
        {
            return BadRequest("Selecione ao menos um item.");
        }

        var valorPago = Math.Round(dto.ValorPago, 2, MidpointRounding.AwayFromZero);

        if (valorPago <= 0)
        {
            return BadRequest("O valor pago deve ser maior que zero.");
        }

        var idsUnicos = dto.IpmIds.Distinct().ToList();
        var agora = DateTime.Now;

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var itensSelecionados = await _context.ItensPorMovimento
            .AsNoTracking()
            .Where(i => idsUnicos.Contains(i.IpmId))
            .ToListAsync();

        if (itensSelecionados.Count != idsUnicos.Count)
        {
            await transaction.RollbackAsync();
            return Conflict("Algum item selecionado não foi encontrado. Atualize a lista e tente novamente.");
        }

        var movimentosIds = itensSelecionados.Select(i => i.MovimentosId!.Value).Distinct().ToList();
        var movimentos = await _context.Movimentos
            .AsNoTracking()
            .Where(m => movimentosIds.Contains(m.MovimentosId))
            .ToListAsync();

        var clientesIds = movimentos.Select(m => m.ClientesId).Distinct().ToList();
        if (clientesIds.Count > 1)
        {
            await transaction.RollbackAsync();
            return BadRequest("Os itens selecionados pertencem a clientes diferentes.");
        }

        if (movimentos.Any(m => m.DataPagamento != null))
        {
            await transaction.RollbackAsync();
            return Conflict("Alguma das vendas selecionadas já foi paga. Atualize a lista e tente novamente.");
        }

        var itensDasVendas = await _context.ItensPorMovimento
            .AsNoTracking()
            .Where(i => movimentosIds.Contains(i.MovimentosId!.Value))
            .ToListAsync();
        var valorTotalDasVendas = itensDasVendas.Sum(i => i.PrecoTotalDiaVenda ?? 0);

        if (dto.ManterItensEmAberto)
        {
            return await QuitarSoOsItensMarcados(
                transaction, valorPago, itensSelecionados, movimentos, itensDasVendas, valorTotalDasVendas, agora);
        }

        var totalEmCentavos = Math.Round(valorTotalDasVendas, 2, MidpointRounding.AwayFromZero);

        if (valorPago > totalEmCentavos)
        {
            await transaction.RollbackAsync();
            return BadRequest("O valor pago não pode ser maior que o total das vendas envolvidas.");
        }

        var valorRestante = totalEmCentavos - valorPago;

        if (valorRestante > 0 && clientesIds[0] == ClienteAvulsoId)
        {
            await transaction.RollbackAsync();
            return BadRequest(
                "Cliente avulso não pode ficar devendo: dê baixa nas vendas inteiras, pelo valor total.");
        }

        Funcionario? funcionario = null;
        if (valorRestante > 0)
        {
            if (dto.FuncionariosId is null)
            {
                await transaction.RollbackAsync();
                return BadRequest("Informe o funcionário responsável para lançar o resto de conta.");
            }

            funcionario = await _context.Funcionarios.AsNoTracking().FirstOrDefaultAsync(f => f.FuncionariosId == dto.FuncionariosId);
            if (funcionario is null)
            {
                await transaction.RollbackAsync();
                return BadRequest("Funcionário não encontrado.");
            }
        }

        var vendasFechadas = 0;
        foreach (var movimento in movimentos)
        {
            if (!await FecharVendaInteira(movimento, agora))
            {
                await transaction.RollbackAsync();
                return Conflict(MensagemVendaAlterada);
            }
            vendasFechadas++;
        }

        int? novoMovimentoId = null;

        if (valorRestante > 0)
        {
            var clienteId = clientesIds[0];
            var cliente = clienteId != null
                ? await _context.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.ClientesId == clienteId)
                : null;

            var novoMovimento = new Movimento
            {
                CodigoMovimento = CodigoMovimentoGerador.Gerar(),
                ClientesId = clienteId,
                ClientesNome = cliente?.Nome ?? movimentos[0].ClientesNome,
                FuncionariosId = funcionario!.FuncionariosId,
                FuncionariosNome = funcionario.Nome,
                ValorTotal = valorRestante,
                DescontoTotal = 0,
                ValorPago = 0,
                DataVenda = agora,
                DataPagamento = null,
                DataCadastro = agora,
                DataUltimoRegistro = agora,
                Deletado = false
            };
            _context.Movimentos.Add(novoMovimento);
            await _context.SaveChangesAsync();

            _context.ItensPorMovimento.Add(new ItemPorMovimento
            {
                MovimentosId = novoMovimento.MovimentosId,
                ProdutosId = ProdutoAvulsoId,
                ProdutosDescricao = "RESTO DE CONTA",
                ProdutosCodigoProduto = null,
                Quantidade = 1,
                PrecoUnitarioDiaVenda = valorRestante,
                PrecoTotalDiaVenda = valorRestante,
                PrecoUnitarioAtual = valorRestante,
                PrecoTotalAtual = valorRestante,
                DataCadastro = agora,
                Deletado = false
            });

            novoMovimentoId = novoMovimento.MovimentosId;
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return Ok(new QuitarItensResultDto(
            vendasFechadas, valorTotalDasVendas, valorPago, Math.Max(valorRestante, 0), novoMovimentoId,
            movimentosIds, []));
    }

    private const string MensagemVendaAlterada =
        "Alguma das vendas foi paga ou alterada por outra pessoa agora mesmo. Atualize a lista e tente novamente.";

    private async Task<bool> FecharVendaInteira(Movimento movimento, DateTime agora)
    {
        var valorLido = movimento.ValorTotal;
        var linhas = await _context.Movimentos
            .Where(m => m.MovimentosId == movimento.MovimentosId && m.DataPagamento == null && m.ValorTotal == valorLido)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.DataPagamento, agora)
                .SetProperty(m => m.ValorPago, m => m.ValorTotal)
                .SetProperty(m => m.DataUltimoRegistro, agora));
        return linhas == 1;
    }

    private async Task<ActionResult<QuitarItensResultDto>> QuitarSoOsItensMarcados(
        IDbContextTransaction transaction,
        decimal valorPago,
        List<ItemPorMovimento> itensSelecionados,
        List<Movimento> movimentos,
        List<ItemPorMovimento> itensDasVendas,
        decimal valorTotalDasVendas,
        DateTime agora)
    {
        var somaMarcados = Math.Round(
            itensSelecionados.Sum(i => i.PrecoTotalDiaVenda ?? 0), 2, MidpointRounding.AwayFromZero);
        if (Math.Abs(valorPago - somaMarcados) > 0.01m)
        {
            await transaction.RollbackAsync();
            return BadRequest("O valor pago precisa ser igual à soma dos itens marcados.");
        }

        var idsMarcados = itensSelecionados.Select(i => i.IpmId).ToHashSet();
        var movimentosPagos = new List<int>();
        var movimentosEmAberto = new List<int>();
        decimal valorQueFicaEmAberto = 0;

        foreach (var movimento in movimentos.OrderBy(m => m.DataVenda).ThenBy(m => m.MovimentosId))
        {
            var itensDaVenda = itensDasVendas.Where(i => i.MovimentosId == movimento.MovimentosId).ToList();
            var marcados = itensDaVenda.Where(i => idsMarcados.Contains(i.IpmId)).ToList();
            var restantes = itensDaVenda.Where(i => !idsMarcados.Contains(i.IpmId)).ToList();

            if (restantes.Count == 0)
            {
                if (!await FecharVendaInteira(movimento, agora))
                {
                    await transaction.RollbackAsync();
                    return Conflict(MensagemVendaAlterada);
                }
                movimentosPagos.Add(movimento.MovimentosId);
                continue;
            }

            var somaDosItens = itensDaVenda.Sum(i => i.PrecoTotalDiaVenda ?? 0);
            if (Math.Abs(somaDosItens - (movimento.ValorTotal ?? 0)) > 0.01m)
            {
                await transaction.RollbackAsync();
                return BadRequest(
                    $"A venda DOC {movimento.CodigoMovimento} tem desconto no total da venda e não pode ser " +
                    "paga só em parte. Marque todos os itens dela ou use Resto de Conta.");
            }

            var valorPagoNaVenda = marcados.Sum(i => i.PrecoTotalDiaVenda ?? 0);
            var valorQueFica = restantes.Sum(i => i.PrecoTotalDiaVenda ?? 0);
            var descontoPorItem = DescontoPorItem.Registrado(
                movimento.DescontoTotal, itensDaVenda.Select(DescontoPorItem.DoItem).ToList());
            var descontoPago = descontoPorItem ? marcados.Sum(DescontoPorItem.DoItem) : 0;
            var descontoQueFica = (movimento.DescontoTotal ?? 0) - descontoPago;

            var valorLido = movimento.ValorTotal;
            var atualizadas = await _context.Movimentos
                .Where(m => m.MovimentosId == movimento.MovimentosId && m.DataPagamento == null && m.ValorTotal == valorLido)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.ValorTotal, valorQueFica)
                    .SetProperty(m => m.DescontoTotal, descontoQueFica)
                    .SetProperty(m => m.DataUltimoRegistro, agora));
            if (atualizadas != 1)
            {
                await transaction.RollbackAsync();
                return Conflict(MensagemVendaAlterada);
            }

            var vendaPaga = new Movimento
            {
                CodigoMovimento = movimento.CodigoMovimento,
                ClientesId = movimento.ClientesId,
                ClientesNome = movimento.ClientesNome,
                FuncionariosId = movimento.FuncionariosId,
                FuncionariosNome = movimento.FuncionariosNome,
                ValorTotal = valorPagoNaVenda,
                DescontoTotal = descontoPago,
                ValorPago = valorPagoNaVenda,
                DataVenda = movimento.DataVenda,
                DataPagamento = agora,
                DataCadastro = agora,
                DataUltimoRegistro = agora,
                Deletado = false
            };
            _context.Movimentos.Add(vendaPaga);
            await _context.SaveChangesAsync();

            var idsDaVenda = marcados.Select(i => i.IpmId).ToList();
            var movidos = await _context.ItensPorMovimento
                .Where(i => idsDaVenda.Contains(i.IpmId) && i.MovimentosId == movimento.MovimentosId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.MovimentosId, vendaPaga.MovimentosId));
            if (movidos != idsDaVenda.Count)
            {
                await transaction.RollbackAsync();
                return Conflict(MensagemVendaAlterada);
            }

            movimentosPagos.Add(vendaPaga.MovimentosId);
            movimentosEmAberto.Add(movimento.MovimentosId);
            valorQueFicaEmAberto += valorQueFica;
        }

        await transaction.CommitAsync();

        return Ok(new QuitarItensResultDto(
            movimentosPagos.Count,
            valorTotalDasVendas,
            somaMarcados,
            Math.Round(valorQueFicaEmAberto, 2, MidpointRounding.AwayFromZero),
            null,
            movimentosPagos,
            movimentosEmAberto));
    }
}
