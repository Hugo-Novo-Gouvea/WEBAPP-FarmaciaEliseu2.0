using System.Globalization;
using System.Text;
using FarmaciaEliseu.Api.DTOs;

namespace FarmaciaEliseu.Api.Services;

public record ComprovanteVenda(int? CodigoMovimento, DateTime? DataVenda, decimal Valor, IEnumerable<ItemMovimentoDto> Itens);

public record ComprovantePagamento(
    string? ClientesNome,
    int? CodigoFichario,
    DateTime? DataPagamento,
    IReadOnlyList<ComprovanteVenda> Vendas,
    decimal TotalDasVendas,
    decimal ValorPago,
    decimal ValorRestante,
    int? CodigoRestoDeConta);

public class CupomService
{
    private const int Cols = 40;
    private const int ColsDescricao = 26;

    private static readonly byte[] BoldOn = { 0x1B, 0x45, 0x01 };
    private static readonly byte[] BoldOff = { 0x1B, 0x45, 0x00 };
    private static readonly byte[] CutPaper = { 0x1D, 0x56, 0x42, 0x00 };
    private static readonly CultureInfo PtBr = new("pt-BR");

    public string GerarBase64Venda(MovimentoDetalheDto venda, int? codigoFichario = null, bool informarValor = true)
    {
        var bytes = BuildReceipt(venda, codigoFichario, informarValor);
        return Convert.ToBase64String(bytes);
    }

    public string GerarBase64ComprovantePagamento(ComprovantePagamento comprovante)
    {
        return Convert.ToBase64String(BuildComprovantePagamento(comprovante));
    }

    private byte[] BuildReceipt(MovimentoDetalheDto venda, int? codigoFichario, bool informarValor)
    {
        bool isFiado = venda.DataPagamento == null;

        var parts = new List<byte[]>();

        AdicionarCabecalho(parts, $"Data: {(venda.DataVenda ?? DateTime.Now):dd/MM/yy HH:mm:ss}", venda.ClientesNome);

        parts.Add(Texto(Line("VENDEDOR: " + ToAscii(venda.FuncionariosNome ?? ""))));

        if (codigoFichario is > 0)
        {
            parts.Add(Texto(Line("FICHARIO: " + codigoFichario)));
        }

        parts.Add(Texto(Line(new string('-', Cols))));

        string header = informarValor
            ? string.Concat(FitLeft("QTD", 4), " ", FitLeft("ITEM", ColsDescricao), " ", FitLeft("TOTAL", 8))
            : string.Concat(FitLeft("QTD", 4), " ", FitLeft("ITEM", ColsDescricao));
        parts.Add(Texto(Line(header)));

        if (venda.Itens != null && venda.Itens.Any())
        {
            foreach (var item in venda.Itens)
            {
                parts.Add(Texto(Line(LinhaItem(item, informarValor))));
            }
        }
        else
        {
            parts.Add(Texto(Line("SEM ITENS REGISTRADOS")));
        }

        parts.Add(Texto(Line(new string('-', Cols))));

        if (informarValor)
        {
            var valorTotal = venda.ValorTotal ?? 0;
            var descontoTotal = venda.DescontoTotal ?? 0;

            if (descontoTotal > 0)
            {
                parts.Add(Texto(Line(RightLine("SUBTOTAL: " + Money(valorTotal + descontoTotal)))));
                parts.Add(Texto(Line(RightLine("DESCONTO: -" + Money(descontoTotal)))));
            }

            parts.Add(BoldOn);
            parts.Add(Texto(Line(RightLine("TOTAL A PAGAR: " + Money(valorTotal)))));
            parts.Add(BoldOff);
        }

        string formaPag = isFiado ? "MARCAR / FIADO" : "DINHEIRO / PAGO";
        parts.Add(Texto(Line("PAGAMENTO: " + ToAscii(formaPag))));

        AdicionarRodape(parts, venda.CodigoMovimento);

        return Juntar(parts);
    }

    private byte[] BuildComprovantePagamento(ComprovantePagamento c)
    {
        var parts = new List<byte[]>();

        AdicionarCabecalho(parts, $"Pago em: {(c.DataPagamento ?? DateTime.Now):dd/MM/yy HH:mm:ss}", c.ClientesNome);

        if (c.CodigoFichario is > 0)
        {
            parts.Add(Texto(Line("FICHARIO: " + c.CodigoFichario)));
        }

        parts.Add(Texto(Line(new string('-', Cols))));
        parts.Add(BoldOn);
        parts.Add(Texto(Line(Center("COMPROVANTE DE PAGAMENTO"))));
        parts.Add(BoldOff);
        parts.Add(Texto(Line($"{c.Vendas.Count} VENDA(S) QUITADA(S)")));
        parts.Add(Texto(Line(new string('-', Cols))));

        foreach (var venda in c.Vendas)
        {
            string doc = venda.CodigoMovimento is > 0 ? $"DOC {venda.CodigoMovimento}" : "DOC -";
            string data = venda.DataVenda is { } d ? d.ToString("dd/MM/yy") : "";
            string esquerda = $"{doc} {data}";
            string valor = Money(venda.Valor);
            parts.Add(BoldOn);
            parts.Add(Texto(Line(FitLeft(esquerda, Cols - valor.Length - 1) + " " + valor)));
            parts.Add(BoldOff);

            foreach (var item in venda.Itens)
            {
                parts.Add(Texto(Line(LinhaItem(item, informarValor: true))));
            }
        }

        parts.Add(Texto(Line(new string('-', Cols))));
        parts.Add(Texto(Line(RightLine("TOTAL DAS VENDAS: " + Money(c.TotalDasVendas)))));
        parts.Add(BoldOn);
        parts.Add(Texto(Line(RightLine("VALOR PAGO: " + Money(c.ValorPago)))));
        parts.Add(BoldOff);

        if (c.ValorRestante > 0)
        {
            parts.Add(BoldOn);
            parts.Add(Texto(Line(RightLine("FICA DEVENDO: " + Money(c.ValorRestante)))));
            parts.Add(BoldOff);
            string docResto = c.CodigoRestoDeConta is > 0 ? $" (DOC {c.CodigoRestoDeConta})" : "";
            parts.Add(Texto(Line(RightLine("LANCADO COMO RESTO DE CONTA" + docResto))));
        }

        parts.Add(Texto(Line("PAGAMENTO: DINHEIRO / PAGO")));

        AdicionarRodape(parts, null);

        return Juntar(parts);
    }

    private static void AdicionarCabecalho(List<byte[]> parts, string linhaData, string? clientesNome)
    {
        parts.Add(Texto(Line("")));

        parts.Add(BoldOn);
        parts.Add(Texto(Line(Center(ToAscii("FARMACIA ELISEU")))));
        parts.Add(BoldOff);

        parts.Add(Texto(Line(Center(ToAscii("Amaro Franco de Oliveira,560,Jardim Sol")))));
        parts.Add(Texto(Line(Center(ToAscii("(19) 98121-6227")))));
        parts.Add(Texto(Line(Center(linhaData))));
        parts.Add(Texto(Line(new string('-', Cols))));

        string nomeCliente = ToAscii(clientesNome ?? "CONSUMIDOR");
        parts.Add(BoldOn);
        parts.Add(Texto(Line("")));
        parts.Add(Texto(Line("CLIENTE: ")));
        parts.Add(Texto(Line(nomeCliente)));
        parts.Add(Texto(Line("")));
        parts.Add(BoldOff);
    }

    private static void AdicionarRodape(List<byte[]> parts, int? codigoMovimento)
    {
        parts.Add(Texto(Line("")));
        parts.Add(Texto(Line("")));
        parts.Add(Texto(Line(Center("________________________________"))));
        parts.Add(Texto(Line(Center("ASSINATURA CLIENTE"))));
        parts.Add(Texto(Line("")));

        if (codigoMovimento is > 0)
            parts.Add(Texto(Line(Center($"DOC: {codigoMovimento}"))));

        parts.Add(Texto(Line(Center("OBRIGADO PELA PREFERENCIA!"))));

        parts.Add(Texto("\r\n\r\n\r\n\r\n\r\n\r\n\r\n\r\n"));
        parts.Add(CutPaper);
    }

    private static string LinhaItem(ItemMovimentoDto item, bool informarValor)
    {
        string desc = ToAscii(item.ProdutosDescricao ?? "");
        if (desc.Length > ColsDescricao) desc = desc[..ColsDescricao];

        string inicioLinha = string.Concat(
            FitRight((item.Quantidade ?? 0).ToString(), 3), "  ",
            FitLeft(desc, ColsDescricao)
        );

        return informarValor
            ? string.Concat(inicioLinha, " ", FitRight(Money(item.PrecoTotalDiaVenda ?? 0), 8))
            : inicioLinha;
    }

    private static byte[] Juntar(List<byte[]> parts)
    {
        int totalBytes = parts.Sum(p => p.Length);
        var buf = new byte[totalBytes];
        int pos = 0;
        foreach (var p in parts)
        {
            Buffer.BlockCopy(p, 0, buf, pos, p.Length);
            pos += p.Length;
        }

        return buf;
    }

    private static byte[] Texto(string s) => Encoding.ASCII.GetBytes(s);

    private static string Line(string s)
    {
        if (s.Length > Cols) s = s[..Cols];
        return s + "\r\n";
    }

    private static string Center(string s)
    {
        s ??= "";
        if (s.Length >= Cols) return s[..Cols];
        int left = (Cols - s.Length) / 2;
        return new string(' ', left) + s;
    }

    private static string Money(decimal v) => v.ToString("N2", PtBr);

    private static string FitLeft(string s, int width)
    {
        s ??= "";
        if (s.Length > width) return s[..width];
        return s.PadRight(width);
    }

    private static string FitRight(string s, int width)
    {
        s ??= "";
        if (s.Length > width) return s[^width..];
        return s.PadLeft(width);
    }

    private static string RightLine(string s)
    {
        s ??= "";
        if (s.Length > Cols) s = s[^Cols..];
        return new string(' ', Math.Max(0, Cols - s.Length)) + s;
    }

    private static string ToAscii(string s)
    {
        s ??= "";
        string n = s.Normalize(NormalizationForm.FormD);
        var semAcento = new string(
            n.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

        var limpo = semAcento.Select(c => c < 0x20 || c == 0x7F ? ' ' : c > 0x7F ? '?' : c).ToArray();
        return new string(limpo).Trim();
    }
}
