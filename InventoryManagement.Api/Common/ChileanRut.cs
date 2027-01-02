namespace InventoryManagement.Api.Common;

/// <summary>
/// Normalización y validación (módulo 11) del RUT chileno.
/// </summary>
public static class ChileanRut
{
    /// <summary>Quita puntos y guion y pasa a mayúsculas: es la forma en que se guarda.</summary>
    public static string Normalize(string rut)
        => rut.Replace(".", "").Replace("-", "").ToUpper();

    public static bool IsValid(string rut)
    {
        var clean = Normalize(rut);
        if (clean.Length < 2) return false;

        var body = clean[..^1];
        var dv = clean[^1];

        if (!long.TryParse(body, out _)) return false;
        if (dv != 'K' && !char.IsDigit(dv)) return false;

        // Algoritmo módulo 11
        int sum = 0, multiplier = 2;
        for (int i = body.Length - 1; i >= 0; i--)
        {
            sum += (body[i] - '0') * multiplier;
            multiplier = multiplier == 7 ? 2 : multiplier + 1;
        }
        var remainder = sum % 11;
        var expectedDv = remainder switch
        {
            0 => '0',
            1 => 'K',
            _ => char.Parse((11 - remainder).ToString())
        };

        return dv == expectedDv;
    }
}
