namespace FacturadorCfe.Nucleo;

/// <summary>
/// Validación de documentos uruguayos.
/// RUT: 12 dígitos; el 12.º es el dígito verificador, calculado con módulo 11 sobre los
/// primeros 11 dígitos y los pesos 4,3,2,9,8,7,6,5,4,3,2.
/// CI: 7 dígitos más el verificador, módulo 10 con los pesos 2,9,8,7,6,3,4.
/// </summary>
public static class Documentos
{
    private static readonly int[] PesosRut = [4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] PesosCi = [2, 9, 8, 7, 6, 3, 4];

    /// <summary>Calcula el dígito verificador de los 11 primeros dígitos de un RUT, o null si no existe (resto 1).</summary>
    public static int? DigitoVerificadorRut(string onceDigitos)
    {
        if (onceDigitos.Length != 11 || !onceDigitos.All(char.IsAsciiDigit))
            throw new ArgumentException("Se esperan 11 dígitos.", nameof(onceDigitos));
        var suma = 0;
        for (var i = 0; i < 11; i++)
            suma += (onceDigitos[i] - '0') * PesosRut[i];
        var digito = 11 - suma % 11;
        return digito switch
        {
            11 => 0,
            10 => null,
            _ => digito,
        };
    }

    public static bool EsRutValido(string? rut)
    {
        if (rut is null || rut.Length != 12 || !rut.All(char.IsAsciiDigit))
            return false;
        var departamento = int.Parse(rut[..2]);
        if (departamento is < 1 or > 21 || rut.Substring(8, 2) != "00")
            return false;
        return DigitoVerificadorRut(rut[..11]) == rut[11] - '0';
    }

    public static bool EsCiValida(string? ci)
    {
        if (string.IsNullOrWhiteSpace(ci))
            return false;
        var digitos = new string(ci.Where(char.IsAsciiDigit).ToArray());
        if (digitos.Length is < 2 or > 8)
            return false;
        digitos = digitos.PadLeft(8, '0');
        var suma = 0;
        for (var i = 0; i < 7; i++)
            suma += (digitos[i] - '0') * PesosCi[i];
        return (10 - suma % 10) % 10 == digitos[7] - '0';
    }
}
