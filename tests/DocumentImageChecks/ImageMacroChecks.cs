using AsciiBlazor.Preview;

internal static class ImageMacroChecks
{
    internal static void Verify()
    {
        const string source = "写真 image:a.svg[左] と image:b.svg[右] 後";
        if (ImageMacro.Find(source, 1)?.Replace(ImageMacro.Field.Width, "80") != "写真 image:a.svg[左] と image:b.svg[右,80] 後")
            throw new Exception("二枚目以外の原文が変化");
        var block = ImageMacro.Find(".窓\nimage::pic.svg[]", 0)!;
        if (block.Replace(ImageMacro.Field.Height, "12") != ".窓\nimage::pic.svg[,,12]" ||
            block.Replace(ImageMacro.Field.Target, "../写真.svg") != ".窓\nimage::../写真.svg[]" ||
            block.Replace(ImageMacro.Field.Alt, "窓") != ".窓\nimage::pic.svg[窓]") throw new Exception("ブロック画像の表記が変化");
        foreach (var value in new[] { "0", "01", "10000", "１", "2.5" })
            if (block.Replace(ImageMacro.Field.Width, value) is not null) throw new Exception("範囲外の幅を受理");
        foreach (var value in new[] { "alt,width=30", "\"alt,one\"", "alt,20,10,custom", "role=custom" })
            if (ImageMacro.Find($"image::p.svg[{value}]", 0) is not null) throw new Exception("複雑な属性のフォーム化");
        if (block.Replace(ImageMacro.Field.Alt, "x,y") is not null || block.Replace(ImageMacro.Field.Target, "a b") is not null)
            throw new Exception("表記を壊す文字を受理");
    }
}
