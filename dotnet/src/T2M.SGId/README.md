# T2M.SGId

Login do SGId, validação de token e integração com o DataCore para APIs ASP.NET Core.

```csharp
builder.Services.AddSGId(builder.Configuration);
// ...
app.UseSGId();
app.MapControllers();
```

```json
{
  "SGId": {
    "ClientId": "", "ClientSecret": "", "PublicKey": "",
    "ApiBaseUrl": "", "LoginUrl": ""
  },
  "Cors": { "AllowedOrigins": [ "https://meusistema.t2mlab.com" ] },
  "DataCore": { "BaseUrl": "" }
}
```

Ajustes opcionais:

```csharp
builder.Services.AddSGId(builder.Configuration, sgid =>
{
    sgid.CurrentUser = (http, user) => new { user.Name, user.Email, user.Roles };
    sgid.ExposedHeaders = ["X-Pagination"];
    sgid.Login = false; // API só para outros sistemas (M2M)
});
```

Documentação completa na wiki interna: **Bibliotecas › SGId**.
