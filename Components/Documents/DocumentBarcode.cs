using System.Globalization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Числовой Code 39 архивной карточки. Точка входит в данные перед кодом, звёздочки ограничивают символ.</summary>
public static class DocumentBarcode
{
    private static readonly string[] Glyphs=
    [
        "01110100011001110101110011000101110","00100011000010000100001000010001110",
        "01110100010000100010001000100011111","11110000010000101110000010000111110",
        "00010001100101010010111110001000010","11111100001111000001000011000101110",
        "00110010001000011110100011000101110","11111000010001000100010000100001000",
        "01110100011000101110100011000101110","01110100011000101111000010001001100"
    ];

    /// <summary>Изображение с полями тишины и человекочитаемым кодом только из цифр.</summary>
    public static byte[] Gif(int id)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        var digits=id.ToString(CultureInfo.InvariantCulture);
        var symbols="*."+digits+"*";
        int[] wideBars=[12,17,18,3,20,5,6,24,9,10];
        const int unit=3,quiet=12;
        var width=(2*quiet+symbols.Length*16-1)*unit;
        var black=new Rgba32(0,0,0);
        using var image=new Image<Rgba32>(width,42*unit,new Rgba32(255,255,255));
        image.Metadata.HorizontalResolution=image.Metadata.VerticalResolution=300;
        var x=quiet;
        foreach (var symbol in symbols)
        {
            var bars=symbol switch { '*'=>12,'.'=>9,_=>wideBars[symbol-'0'] };
            var gap=symbol is '*' or '.' ? 0 : 1;
            var start=x;
            for (var k=0;k<5;k++)
            {
                var size=(bars & 1<<k)!=0 ? 3 : 1;
                for (var xx=x*unit;xx<(x+size)*unit;xx++)
                    for (var y=0;y<30*unit;y++) image[xx,y]=black;
                x+=size+(k==gap ? 3 : 1);
            }
            if (!char.IsAsciiDigit(symbol)) continue;
            var bitmap=Glyphs[symbol-'0'];
            for (var yy=0;yy<7*unit;yy++)
                for (var xx=0;xx<5*unit;xx++)
                    if (bitmap[yy/unit*5+xx/unit]=='1') image[(start+5)*unit+xx,32*unit+yy]=black;
        }
        using var stream=new MemoryStream();
        image.SaveAsGif(stream);
        return stream.ToArray();
    }
}
