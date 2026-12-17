using FarmaciaEliseu.Api.Data;
using FarmaciaEliseu.Api.DTOs;
using FarmaciaEliseu.Api.Mapping;
using FarmaciaEliseu.Api.Models;
using FarmaciaEliseu.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FarmaciaEliseu.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MovimentosController : ControllerBase
{
    private const int ClienteAvulsoId = 1;

    private readonly FarmaciaContext _context;
    private readonly CupomService _cupomService;

    public MovimentosController(FarmaciaContext context, CupomService cupomService)
    {
        _context = context;
        _cupomService = cupomService;
    }

    private async Task<PagedResult<MovimentoDto>> BuscarPaginado(
        IQueryable<Movimento> baseQuery, int page, int pageSize, string? search, bool maisAntigosPrimeiro = false)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = baseQuery.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var termoComoCodigo = int.TryParse(term, out var codigo) ? codigo : (int?)null;

            query = query.Where(m =>
                (m.ClientesNome != null && EF.Functions.ILike(m.ClientesNome, $"%{term}%")) ||
                (m.FuncionariosNome != null && EF.Functions.ILike(m.FuncionariosNome, $"%{term}%")) ||
                (termoComoCodigo != null && m.CodigoMovimento == termoComoCodigo));
        }

        var totalCount = await query.CountAsync();
        var ordenada = maisAntigosPrimeiro
            ? query.OrderBy(m => m.DataVenda)
            : query.OrderByDescending(m => m.DataVenda);
        var movimentos = await ordenada
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<MovimentoDto>(movimentos.Select(MovimentoMapper.ToDto), totalCount);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<MovimentoDto>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null)
    {
        return Ok(await BuscarPaginado(_context.Movimentos, page, pageSize, search));
    }

    [HttpGet("pendentes")]
    public async Task<ActionResult<PagedResult<MovimentoDto>>> GetPendentes(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null)
    {
        var baseQuery = _context.Movimentos.Where(m => m.DataPagamento == null);
        return Ok(await BuscarPaginado(baseQuery, page, pageSize, search));
    }

    [HttpGet("cobranca")]
    public async Task<ActionResult<PagedResult<MovimentoDto>>> GetCobranca(
        [FromQuery] int dias = 30,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null)
    {
        dias = Math.Max(dias, 0);
        var limite = DateTime.Now.Date.AddDays(-dias);

        var baseQuery = _context.Movimentos.Where(m => m.DataPagamento == null && m.DataVenda <= limite);
        return Ok(await BuscarPaginado(baseQuery, page, pageSize, search, maisAntigosPrimeiro: true));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<MovimentoDetalheDto>> GetById(int id)
    {
        var movimento = await _context.Movimentos.AsNoTracking().FirstOrDefaultAsync(m => m.MovimentosId == id);
        if (movimento is null) return NotFound();

        var itens = await _context.ItensPorMovimento
            .AsNoTracking()
            .Where(i => i.MovimentosId == id)
            .OrderBy(i => i.ProdutosDescricao)
            .ToListAsync();

        return Ok(MovimentoMapper.ToDetalheDto(movimento, itens));
    }

    [HttpGet("{id:int}/cupom")]
    public async Task<ActionResult<CupomDto>> GetCupom(int id, [FromQuery] bool informarValor = true)
    {
        var movimento = await _context.Movimentos.AsNoTracking().FirstOrDefaultAsync(m => m.MovimentosId == id);
        if (movimento is null) return NotFound();

        var itens = await _context.ItensPorMovimento
            .AsNoTracking()
            .Where(i => i.MovimentosId == id)
            .OrderBy(i => i.ProdutosDescricao)
            .ToListAsync();

        int? codigoFichario = null;
        if (movimento.ClientesId != null)
        {
            codigoFichario = await _context.Clientes
                .Where(c => c.ClientesId == movimento.ClientesId)
                .Select(c => c.CodigoFichario)
                .FirstOrDefaultAsync();
        }

        var detalhe = MovimentoMapper.ToDetalheDto(movimento, itens);
        var base64 = _cupomService.GerarBase64Venda(detalhe, codigoFichario, informarValor);

        return Ok(new CupomDto(base64));
    }

    [HttpGet("comprovante-pagamento")]
    public async Task<ActionResult<CupomDto>> GetComprovantePagamento(
        [FromQuery] List<int> ids, [FromQuery] int? restoId = null, [FromQuery] List<int>? abertos = null)
    {
        var idsUnicos = ids.Distinct().ToList();
        if (idsUnicos.Count == 0) return BadRequest("Informe as vendas que foram pagas.");

        var movimentos = await _context.Movimentos
            .AsNoTracking()
            .Where(m => idsUnicos.Contains(m.MovimentosId))
            .ToListAsync();

        if (movimentos.Count != idsUnicos.Count) return NotFound("Alguma das vendas não foi encontrada.");
        if (movimentos.Any(m => m.DataPagamento == null))
            return BadRequest("Alguma das vendas ainda não foi paga.");

        var clientesIds = movimentos.Select(m => m.ClientesId).Distinct().ToList();
        if (clientesIds.Count > 1) return BadRequest("As vendas pertencem a clientes diferentes.");

        Movimento? resto = null;
        if (restoId is not null)
        {
            resto = await _context.Movimentos.AsNoTracking().FirstOrDefaultAsync(m => m.MovimentosId == restoId);
            if (resto is null) return NotFound("A venda de resto de conta não foi encontrada.");
            if (resto.ClientesId != clientesIds[0])
                return BadRequest("O resto de conta pertence a outro cliente.");
        }

        var idsAbertos = (abertos ?? []).Distinct().ToList();
        var vendasEmAberto = await _context.Movimentos
            .AsNoTracking()
            .Where(m => idsAbertos.Contains(m.MovimentosId))
            .ToListAsync();
        if (vendasEmAberto.Count != idsAbertos.Count) return NotFound("Alguma venda em aberto não foi encontrada.");
        if (vendasEmAberto.Any(m => m.DataPagamento != null))
            return BadRequest("Alguma das vendas que continuariam em aberto já foi paga.");
        if (vendasEmAberto.Any(m => m.ClientesId != clientesIds[0]))
            return BadRequest("Alguma venda em aberto pertence a outro cliente.");

        var todosOsIds = idsUnicos.Concat(idsAbertos).ToList();
        var itens = await _context.ItensPorMovimento
            .AsNoTracking()
            .Where(i => todosOsIds.Contains(i.MovimentosId!.Value))
            .OrderBy(i => i.ProdutosDescricao)
            .ToListAsync();

        var vendas = movimentos
            .OrderBy(m => m.DataVenda)
            .ThenBy(m => m.MovimentosId)
            .Select(m =>
            {
                var itensDaVenda = itens.Where(i => i.MovimentosId == m.MovimentosId).ToList();
                var valor = Math.Round(itensDaVenda.Sum(i => i.PrecoTotalDiaVenda ?? 0), 2, MidpointRounding.AwayFromZero);
                return new ComprovanteVenda(
                    m.CodigoMovimento, m.DataVenda, valor, itensDaVenda.Select(MovimentoMapper.ToItemDto).ToList());
            })
            .ToList();

        var itensEmAberto = vendasEmAberto
            .OrderBy(m => m.DataVenda)
            .ThenBy(m => m.MovimentosId)
            .SelectMany(m => itens.Where(i => i.MovimentosId == m.MovimentosId))
            .Select(MovimentoMapper.ToItemDto)
            .ToList();
        var valorEmAberto = Math.Round(
            vendasEmAberto.Sum(m => m.ValorTotal ?? 0), 2, MidpointRounding.AwayFromZero);

        var totalPagoNasVendas = vendas.Sum(v => v.Valor);
        var valorDoResto = Math.Round(resto?.ValorTotal ?? 0, 2, MidpointRounding.AwayFromZero);
        var valorRestante = valorDoResto + valorEmAberto;
        var totalDasVendas = totalPagoNasVendas + valorEmAberto;

        int? codigoFichario = null;
        string? nomeCliente = movimentos[0].ClientesNome;
        if (clientesIds[0] != null)
        {
            var cliente = await _context.Clientes
                .AsNoTracking()
                .Where(c => c.ClientesId == clientesIds[0])
                .Select(c => new { c.Nome, c.CodigoFichario })
                .FirstOrDefaultAsync();
            if (cliente is not null)
            {
                codigoFichario = cliente.CodigoFichario;
                nomeCliente = cliente.Nome ?? nomeCliente;
            }

            if (clientesIds[0] == ClienteAvulsoId)
            {
                var nomesDigitados = movimentos.Select(m => m.ClientesNome).Distinct().ToList();
                nomeCliente = nomesDigitados.Count == 1 ? nomesDigitados[0] : nomeCliente;
            }
        }

        var comprovante = new ComprovantePagamento(
            nomeCliente,
            codigoFichario,
            movimentos.Max(m => m.DataPagamento),
            vendas,
            totalDasVendas,
            totalPagoNasVendas - valorDoResto,
            valorRestante,
            resto?.CodigoMovimento,
            itensEmAberto);

        return Ok(new CupomDto(_cupomService.GerarBase64ComprovantePagamento(comprovante)));
    }

    [HttpPost("{id:int}/marcar-pago")]
    public async Task<ActionResult<MovimentoDto>> MarcarComoPago(int id)
    {
        var agora = DateTime.Now;

        var linhasAfetadas = await _context.Movimentos
            .Where(m => m.MovimentosId == id && m.DataPagamento == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.DataPagamento, agora)
                .SetProperty(m => m.ValorPago, m => m.ValorTotal)
                .SetProperty(m => m.DataUltimoRegistro, agora));

        if (linhasAfetadas == 0)
        {
            var existe = await _context.Movimentos.AnyAsync(m => m.MovimentosId == id);
            if (!existe) return NotFound();

            return Conflict("Este movimento já está marcado como pago (talvez por outra pessoa agora mesmo).");
        }

        var movimento = await _context.Movimentos.AsNoTracking().FirstAsync(m => m.MovimentosId == id);
        return Ok(MovimentoMapper.ToDto(movimento));
    }

    [HttpPost("{id:int}/cancelar")]
    public async Task<IActionResult> Cancelar(int id)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var linhasAfetadas = await _context.Movimentos
            .Where(m => m.MovimentosId == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.Deletado, true)
                .SetProperty(m => m.DataUltimoRegistro, DateTime.Now));

        if (linhasAfetadas == 0)
        {
            await transaction.RollbackAsync();
            return NotFound();
        }

        await _context.ItensPorMovimento
            .Where(i => i.MovimentosId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.Deletado, true));

        await transaction.CommitAsync();

        return NoContent();
    }
}
