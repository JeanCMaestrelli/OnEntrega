using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OnEntrega.Infrastructure.Authentication;
using OnEntrega.Infrastructure.Persistence;

namespace OnEntrega.Api.Authentication;

public static class BootstrapAdmin
{
    public static Task RunAsync(IServiceProvider services, IConfiguration config) =>
        EnsureAsync(services, config, required: true);

    public static Task EnsureConfiguredAsync(IServiceProvider services, IConfiguration config) =>
        EnsureAsync(services, config, required: false);

    private static async Task EnsureAsync(IServiceProvider services, IConfiguration config, bool required)
    {
        var email = config["Bootstrap:Email"]?.Trim();
        var password = config["Bootstrap:Password"];
        if (!required && string.IsNullOrWhiteSpace(email) && string.IsNullOrEmpty(password)) return;
        if (string.IsNullOrWhiteSpace(email) || email.Length > 256 || !new EmailAddressAttribute().IsValid(email))
            throw new InvalidOperationException("Configure Bootstrap__Email com um e-mail válido.");

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Serialize first-access provisioning across instances; the lock is released with the transaction.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(741838419341)");
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (!existing.IsPlatformAdmin || !existing.IsActive)
                throw new InvalidOperationException("O e-mail de bootstrap pertence a uma conta existente sem acesso administrativo ativo. Nenhuma conta foi alterada.");
            await transaction.CommitAsync();
            Console.WriteLine("Administrador da plataforma já existe; acesso e senha preservados.");
            return;
        }
        if (string.IsNullOrEmpty(password) || password.Length > 128)
            throw new InvalidOperationException("Configure Bootstrap__Password com uma senha de até 128 caracteres que atenda à política do Identity.");
        var result = await users.CreateAsync(new AppUser
        {
            Id = Guid.NewGuid(), Email = email, UserName = email, IsPlatformAdmin = true
        }, password);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Code)));
        await transaction.CommitAsync();
        Console.WriteLine("Administrador da plataforma criado. A senha inicial não será reaplicada nas próximas inicializações.");
    }
}
