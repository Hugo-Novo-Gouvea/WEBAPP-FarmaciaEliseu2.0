using FarmaciaEliseu.Api.DTOs;
using FarmaciaEliseu.Api.Models;

namespace FarmaciaEliseu.Api.Services;

public static class DescontoPorItem
{
    public static decimal DoItem(decimal? precoTotalAtual, decimal? precoTotalDiaVenda) =>
        Math.Max((precoTotalAtual ?? 0) - (precoTotalDiaVenda ?? 0), 0);

    public static decimal DoItem(ItemMovimentoDto item) => DoItem(item.PrecoTotalAtual, item.PrecoTotalDiaVenda);

    public static decimal DoItem(ItemPorMovimento item) => DoItem(item.PrecoTotalAtual, item.PrecoTotalDiaVenda);

    public static bool Registrado(decimal? descontoTotal, IReadOnlyCollection<decimal> descontosDosItens)
    {
        if (descontoTotal is not > 0) return false;
        var soma = descontosDosItens.Sum();
        if (soma <= 0) return false;
        return Math.Abs(soma - descontoTotal.Value) <= 0.01m * Math.Max(1, descontosDosItens.Count);
    }
}
