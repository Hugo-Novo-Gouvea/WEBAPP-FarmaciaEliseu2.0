namespace FarmaciaEliseu.Api.Services;

public static class CodigoMovimentoGerador
{
    public static int Gerar() => Random.Shared.Next(100_000, 1_000_000);
}
