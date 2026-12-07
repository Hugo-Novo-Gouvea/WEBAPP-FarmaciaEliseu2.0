using FarmaciaEliseu.Api.Data;
using FarmaciaEliseu.Api.DTOs;
using FarmaciaEliseu.Api.Models;
using FarmaciaEliseu.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace FarmaciaEliseu.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProdutosController : ControllerBase
{
    public const int LimiteBuscaPorNome = 200;

    private readonly FarmaciaContext _context;

    public ProdutosController(FarmaciaContext context)
    {
        _context = context;
    }

    private static ProdutoDto ToDto(Produto p) => new(
        p.ProdutosId, p.Descricao, p.UnidadeMedida, p.PrecoCompra, p.PrecoVenda,
        p.Localizacao, p.Laboratorio, p.Principio, p.Generico, p.CodigoProduto,
        p.CodigoBarras, p.DataCadastro, p.DataUltimoRegistro);

    private static IQueryable<Produto> FiltrarPorDescricao(IQueryable<Produto> consulta, string[] palavras)
    {
        foreach (var palavra in palavras)
        {
            var padrao = $"%{palavra}%";
            consulta = consulta.Where(p => EF.Functions.ILike(
                FarmaciaContext.Translate(p.Descricao!, BuscaTexto.Acentuados, BuscaTexto.SemAcento), padrao));
        }
        return consulta;
    }

    private static string EscaparRegex(string palavra) =>
        string.Concat(palavra.Select(c => char.IsAsciiLetterOrDigit(c) ? c.ToString() : $"\\{c}"));

    private static IOrderedQueryable<Produto> OrdenarPorRelevancia(IQueryable<Produto> consulta, string[] palavras)
    {
        var comecaComTermo = $"{string.Join(' ', palavras)}%";
        var qualquerPalavra = string.Join('|', palavras.Select(EscaparRegex));
        var comecaComPalavra = $"^({qualquerPalavra})";
        var temPalavraIniciando = $"(^|[^A-Za-z0-9])({qualquerPalavra})";
        return consulta
            .OrderBy(p =>
                EF.Functions.ILike(FarmaciaContext.Translate(p.Descricao!, BuscaTexto.Acentuados, BuscaTexto.SemAcento), comecaComTermo) ? 0
                : Regex.IsMatch(FarmaciaContext.Translate(p.Descricao!, BuscaTexto.Acentuados, BuscaTexto.SemAcento), comecaComPalavra, RegexOptions.IgnoreCase) ? 1
                : Regex.IsMatch(FarmaciaContext.Translate(p.Descricao!, BuscaTexto.Acentuados, BuscaTexto.SemAcento), temPalavraIniciando, RegexOptions.IgnoreCase) ? 2
                : 3)
            .ThenBy(p => p.Descricao)
            .ThenBy(p => p.ProdutosId);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var consulta = _context.Produtos.AsNoTracking();
        var palavras = Array.Empty<string>();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var termo = search.Trim();
            palavras = BuscaTexto.Palavras(termo);
            var idsPorDescricao = FiltrarPorDescricao(
                _context.Produtos.Where(p => p.Descricao != null), palavras).Select(p => p.ProdutosId);
            consulta = consulta.Where(p =>
                (palavras.Length > 0 && idsPorDescricao.Contains(p.ProdutosId)) ||
                (p.CodigoBarras != null && EF.Functions.ILike(p.CodigoBarras, $"%{termo}%")));
        }

        var totalCount = await consulta.CountAsync();
        var ordenada = palavras.Length > 0
            ? OrdenarPorRelevancia(consulta, palavras)
            : consulta.OrderBy(p => p.Descricao).ThenBy(p => p.ProdutosId);
        var produtos = await ordenada
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new PagedResult<ProdutoDto>(produtos.Select(ToDto), totalCount));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProdutoDto>> GetById(int id)
    {
        var produto = await _context.Produtos.AsNoTracking().FirstOrDefaultAsync(p => p.ProdutosId == id);
        if (produto is null) return NotFound();
        return Ok(ToDto(produto));
    }

    [HttpGet("buscar")]
    public async Task<ActionResult> Buscar([FromQuery] string? codigoBarras, [FromQuery] string? nome)
    {
        if (!string.IsNullOrWhiteSpace(codigoBarras))
        {
            var produto = await _context.Produtos.AsNoTracking()
                .FirstOrDefaultAsync(p => p.CodigoBarras == codigoBarras);
            if (produto is null) return NotFound();
            return Ok(ToDto(produto));
        }

        if (!string.IsNullOrWhiteSpace(nome))
        {
            var palavras = BuscaTexto.Palavras(nome);
            if (palavras.Length == 0) return Ok(Array.Empty<ProdutoDto>());

            var consulta = FiltrarPorDescricao(
                _context.Produtos.AsNoTracking().Where(p => p.Descricao != null), palavras);

            var produtos = await OrdenarPorRelevancia(consulta, palavras)
                .Take(LimiteBuscaPorNome)
                .ToListAsync();
            return Ok(produtos.Select(ToDto));
        }

        return BadRequest("Informe codigoBarras ou nome para buscar.");
    }

    [HttpPost]
    public async Task<ActionResult<ProdutoDto>> Create(ProdutoCreateDto dto)
    {
        var now = DateTime.Now;
        var produto = new Produto
        {
            Descricao = dto.Descricao,
            UnidadeMedida = dto.UnidadeMedida,
            PrecoCompra = dto.PrecoCompra,
            PrecoVenda = dto.PrecoVenda,
            Localizacao = dto.Localizacao,
            Laboratorio = dto.Laboratorio,
            Principio = dto.Principio,
            Generico = dto.Generico,
            CodigoProduto = dto.CodigoProduto,
            CodigoBarras = dto.CodigoBarras,
            DataCadastro = now,
            DataUltimoRegistro = now,
            Deletado = false
        };

        _context.Produtos.Add(produto);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = produto.ProdutosId }, ToDto(produto));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ProdutoUpdateDto dto)
    {
        var produto = await _context.Produtos.FirstOrDefaultAsync(p => p.ProdutosId == id);
        if (produto is null) return NotFound();

        produto.Descricao = dto.Descricao;
        produto.UnidadeMedida = dto.UnidadeMedida;
        produto.PrecoCompra = dto.PrecoCompra;
        produto.PrecoVenda = dto.PrecoVenda;
        produto.Localizacao = dto.Localizacao;
        produto.Laboratorio = dto.Laboratorio;
        produto.Principio = dto.Principio;
        produto.Generico = dto.Generico;
        produto.CodigoProduto = dto.CodigoProduto;
        produto.CodigoBarras = dto.CodigoBarras;
        produto.DataUltimoRegistro = DateTime.Now;

        await _context.SaveChangesAsync();
        return Ok(ToDto(produto));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var produto = await _context.Produtos.FirstOrDefaultAsync(p => p.ProdutosId == id);
        if (produto is null) return NotFound();

        produto.Deletado = true;
        produto.DataUltimoRegistro = DateTime.Now;
        await _context.SaveChangesAsync();

        return NoContent();
    }
}
