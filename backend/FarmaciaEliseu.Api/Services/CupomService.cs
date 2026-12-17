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
    int? CodigoRestoDeConta,
    IReadOnlyList<ItemMovimentoDto> ItensEmAberto);

public class CupomService
{
    private const int Cols = 40;
    private const int ColsDescricao = 26;

    private static readonly byte[] BoldOn = { 0x1B, 0x45, 0x01 };
    private static readonly byte[] BoldOff = { 0x1B, 0x45, 0x00 };
    private static readonly byte[] CutPaper = { 0x1D, 0x56, 0x42, 0x00 };
    private static readonly byte[] LetraGrandeOn = { 0x1B, 0x21, 0x38 };
    private static readonly byte[] LetraGrandeOff = { 0x1B, 0x21, 0x00 };
    private const int ColsLetraGrande = Cols / 2;
    private const string APrazo = "A PRAZO";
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

        bool mostrarAPrazo = !informarValor && isFiado;
        string header = informarValor || mostrarAPrazo
            ? string.Concat(FitLeft("QTD", 4), " ", FitLeft("ITEM", ColsDescricao), " ", FitLeft("TOTAL", 8))
            : string.Concat(FitLeft("QTD", 4), " ", FitLeft("ITEM", ColsDescricao));
        parts.Add(Texto(Line(header)));

        var itens = venda.Itens?.ToList() ?? [];
        bool descontoPorItem = informarValor
            && DescontoPorItem.Registrado(venda.DescontoTotal, itens.Select(DescontoPorItem.DoItem).ToList());

        if (itens.Count > 0)
        {
            foreach (var item in itens)
            {
                if (mostrarAPrazo)
                {
                    parts.Add(Texto(Line(LinhaItem(item, informarValor: false) + " " + FitRight(APrazo, 8))));
                }
                else if (descontoPorItem && DescontoPorItem.DoItem(item) > 0)
                {
                    parts.AddRange(LinhasItemComDesconto(item));
                }
                else
                {
                    parts.Add(Texto(Line(LinhaItem(item, informarValor))));
                }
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

        bool pagoEmParte = !isFiado && venda.ValorPago is { } pago && venda.ValorTotal is { } total && pago < total - 0.005m;
        string formaPag = isFiado ? "MARCAR / FIADO" : pagoEmParte ? "PAGO EM PARTE" : "DINHEIRO / PAGO";
        parts.Add(Texto(Line("PAGAMENTO: " + ToAscii(formaPag))));
        if (pagoEmParte && informarValor)
        {
            parts.Add(Texto(Line(RightLine("VALOR PAGO: " + Money(venda.ValorPago!.Value)))));
        }

        AdicionarRodape(parts, [venda.CodigoMovimento]);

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
        parts.Add(Texto(Line(c.ItensEmAberto.Count > 0 ? "ITENS PAGOS:" : $"{c.Vendas.Count} VENDA(S) QUITADA(S)")));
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
            if (c.ItensEmAberto.Count > 0)
            {
                parts.Add(Texto(Line(new string('-', Cols))));
                parts.Add(Texto(Line("CONTINUAM EM ABERTO:")));
                foreach (var item in c.ItensEmAberto)
                {
                    parts.Add(Texto(Line(LinhaItem(item, informarValor: true))));
                }
            }

            parts.Add(Texto(Line(new string('-', Cols))));
            parts.Add(LetraGrandeOn);
            parts.Add(Texto(Line(CenterEm("FICA DEVENDO:", ColsLetraGrande))));
            parts.Add(Texto(Line(CenterEm("R$ " + Money(c.ValorRestante), ColsLetraGrande))));
            parts.Add(LetraGrandeOff);
            parts.Add(Texto(Line(new string('-', Cols))));
        }

        parts.Add(Texto(Line("PAGAMENTO: DINHEIRO / PAGO")));

        var docsDoRodape = c.CodigoRestoDeConta is > 0
            ? [c.CodigoRestoDeConta]
            : c.Vendas.Select(v => v.CodigoMovimento).ToList();
        AdicionarRodape(parts, docsDoRodape);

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

    private static void AdicionarRodape(List<byte[]> parts, IReadOnlyList<int?> codigosMovimento)
    {
        parts.Add(Texto(Line("")));
        parts.Add(Texto(Line("")));
        parts.Add(Texto(Line(Center("________________________________"))));
        parts.Add(Texto(Line(Center("ASSINATURA CLIENTE"))));
        parts.Add(Texto(Line("")));

        foreach (var linha in LinhasDeDoc(codigosMovimento))
            parts.Add(Texto(Line(Center(linha))));

        parts.Add(Texto(Line(Center("OBRIGADO PELA PREFERENCIA!"))));

        parts.Add(Texto("\r\n\r\n\r\n\r\n\r\n\r\n\r\n\r\n"));
        parts.Add(CutPaper);
    }

    private static IEnumerable<string> LinhasDeDoc(IReadOnlyList<int?> codigos)
    {
        var docs = codigos.Where(c => c is > 0).Select(c => c!.Value.ToString()).Distinct().ToList();
        if (docs.Count == 0) yield break;

        var linha = "DOC: " + docs[0];
        foreach (var doc in docs.Skip(1))
        {
            if (linha.Length + 3 + doc.Length > Cols)
            {
                yield return linha;
                linha = "     " + doc;
            }
            else
            {
                linha += " / " + doc;
            }
        }
        yield return linha;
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

    private static IEnumerable<byte[]> LinhasItemComDesconto(ItemMovimentoDto item)
    {
        decimal bruto = item.PrecoTotalAtual ?? 0;
        decimal liquido = item.PrecoTotalDiaVenda ?? 0;
        decimal desconto = Math.Round(bruto - liquido, 2, MidpointRounding.AwayFromZero);
        decimal percentual = PercentualDigitado(bruto, liquido);

        var semDesconto = item with { PrecoTotalDiaVenda = bruto };
        yield return Texto(Line(LinhaItem(semDesconto, informarValor: true)));
        yield return Texto(Line(RightLine(
            $"DESC {percentual.ToString("0.##", PtBr)}% -{Money(desconto)} = {Money(liquido)}")));
    }

    private static decimal PercentualDigitado(decimal bruto, decimal liquido)
    {
        if (bruto <= 0) return 0;
        var liquidoEmCentavos = Math.Round(liquido, 2, MidpointRounding.AwayFromZero);
        var exato = (bruto - liquidoEmCentavos) / bruto * 100;
        foreach (var casas in new[] { 0, 1, 2 })
        {
            var candidato = Math.Round(exato, casas, MidpointRounding.AwayFromZero);
            var comDesconto = Math.Round(bruto - bruto * candidato / 100, 2, MidpointRounding.AwayFromZero);
            if (comDesconto == liquidoEmCentavos) return candidato;
        }
        return Math.Round(exato, 2, MidpointRounding.AwayFromZero);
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

    private static string Center(string s) => CenterEm(s, Cols);

    private static string CenterEm(string s, int largura)
    {
        s ??= "";
        if (s.Length >= largura) return s[..largura];
        int left = (largura - s.Length) / 2;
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
