using Eap.Api.Endpoints;
using Eap.Api.Hosting;
using Eap.Api.Identity;

// Outil d'administration : empreinte d'un mot de passe pour le mode Local (mot de passe lu sur l'entrée standard).
//   echo "mot de passe" | dotnet Eap.Api.dll hash-password
if (args is ["hash-password"])
{
    // Windows PowerShell ajoute une marque d'ordre d'octets (BOM) en tête de ce qu'il envoie : elle ne fait pas partie du mot de passe.
    Console.WriteLine(PasswordHasher.Hash((Console.ReadLine() ?? "").TrimStart('\uFEFF')));
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddAgentPlatform(builder.Configuration, builder.Environment.ContentRootPath)
    .AddUsageLedger(builder.Configuration)
    .AddTracing(builder.Configuration);
var auth = builder.Services.AddCallerIdentity(builder.Configuration);

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();      // page de démonstration (wwwroot)
app.UseCallerIdentity(auth);

app.MapHealthEndpoints()
   .MapAccountEndpoints(auth)
   .MapAgentEndpoints()
   .MapFinOpsEndpoints();

app.Run();

public partial class Program;
