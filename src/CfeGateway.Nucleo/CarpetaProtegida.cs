using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CfeGateway.Nucleo;

/// <summary>
/// Carpeta de la configuración (configuracion.json y clave-admin.txt): se crea sin heredar permisos,
/// solo para SYSTEM, Administradores y el usuario que la crea. Así otros usuarios de la PC no leen las claves.
/// </summary>
public static class CarpetaProtegida
{
    /// <summary>Crea la carpeta con permisos restringidos. Si ya existe, no la toca.</summary>
    public static void Crear(string carpeta)
    {
        if (Directory.Exists(carpeta))
            return;
        if (Path.GetDirectoryName(Path.GetFullPath(carpeta)) is { Length: > 0 } padre)
            Directory.CreateDirectory(padre);
        if (OperatingSystem.IsWindows())
            new DirectoryInfo(carpeta).Create(Permisos());
        else
            Directory.CreateDirectory(carpeta);
    }

    [SupportedOSPlatform("windows")]
    public static DirectorySecurity Permisos()
    {
        var seguridad = new DirectorySecurity();
        seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        void Dar(IdentityReference quien) => seguridad.AddAccessRule(new FileSystemAccessRule(quien, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Dar(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        Dar(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        // El usuario que la crea (por ejemplo al tocar "Iniciar servicio" en la consola) sigue pudiendo usarla.
        using var identidad = WindowsIdentity.GetCurrent();
        if (identidad.User is { } usuario && !usuario.IsWellKnown(WellKnownSidType.LocalSystemSid))
            Dar(usuario);
        return seguridad;
    }
}
