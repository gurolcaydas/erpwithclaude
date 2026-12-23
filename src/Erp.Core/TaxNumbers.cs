namespace Erp.Core;

/// <summary>Turkish tax numbers: a company has a 10-digit VKN, a person an 11-digit TCKN. The last digits are check digits.</summary>
public static class TaxNumbers
{
    public static bool IsValid(string number) => number.All(char.IsAsciiDigit) && number.Length switch { 10 => Vkn(number), 11 => Tckn(number), _ => false };

    private static bool Vkn(string s)
    {
        var sum = 0;
        for (var i = 0; i < 9; i++)
        {
            var a = (s[i] - '0' + 9 - i) % 10;
            var b = a * (1 << (9 - i)) % 9;
            sum += a != 0 && b == 0 ? 9 : b;
        }
        return (10 - sum % 10) % 10 == s[9] - '0';
    }

    private static bool Tckn(string s)
    {
        int D(int i) => s[i] - '0';
        var odd = D(0) + D(2) + D(4) + D(6) + D(8);
        var even = D(1) + D(3) + D(5) + D(7);
        return D(0) != 0 && ((odd * 7 - even) % 10 + 10) % 10 == D(9) && (odd + even + D(9)) % 10 == D(10);
    }
}
