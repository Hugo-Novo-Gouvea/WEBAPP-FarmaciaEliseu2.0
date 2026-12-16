namespace FarmaciaEliseu.Api.DTOs;

public record ItemPendenteDto(
    int IpmId,
    int MovimentosId,
    int? CodigoMovimento,
    int? ClientesId,
    string? ClientesNome,
    string? ProdutosDescricao,
    string? ProdutosCodigoProduto,
    int? Quantidade,
    decimal? PrecoTotalDiaVenda,
    DateTime? DataVenda
);

public record QuitarItensInputDto(
    List<int> IpmIds,
    decimal ValorPago,
    int? FuncionariosId,
    bool ManterItensEmAberto = false
);

public record QuitarItensResultDto(
    int VendasFechadas,
    decimal ValorTotalDasVendas,
    decimal ValorPago,
    decimal ValorRestante,
    int? NovoMovimentoId,
    List<int> MovimentosPagos,
    List<int> MovimentosEmAberto
);
