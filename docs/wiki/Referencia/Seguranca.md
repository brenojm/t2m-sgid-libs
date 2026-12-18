# Segurança

Regras que os pacotes garantem e regras que continuam sendo responsabilidade de cada
sistema.

## O que os pacotes garantem

| Proteção | Como |
|---|---|
| Token forjado | Assinatura RS256 sempre conferida. `none`, HMAC e outros algoritmos são recusados |
| Token vencido | Expiração obrigatória, tolerância máxima de 300 s |
| Configuração errada silenciosa | A aplicação não sobe sem `ClientId`, `PublicKey` ou com chave pública inválida |
| Login forjado (CSRF no callback) | `state` aleatório, guardado em cookie e comparado em tempo constante |
| Token roubado por script | No modo `server`, o cookie de sessão é `HttpOnly` |
| CSRF nas alterações | Antiforgery exigido quando a credencial é o cookie |
| Secret exposto | No modo `server`, o secret fica só na API |
| Vazamento em erro | 401/403 não dizem o motivo técnico ao cliente; o log diz |

## Responsabilidade do sistema

- **Autorizar na API.** A guarda do frontend só esconde telas. Toda rota precisa de
  `[Authorize]` com a role certa.
- **Guardar o secret no cofre.** Nunca em repositório, `.env` de frontend, chat ou e-mail.
- **Não registrar o token.** Nem em log, nem em mensagem de erro, nem em telemetria.
- **Proteger as alterações.** Com o filtro global de antiforgery, ou rota a rota.
- **CORS com origens explícitas.** `AllowAnyOrigin` com credenciais é recusado pelo
  navegador, e `SetIsOriginAllowed(_ => true)` abre a API para qualquer site.
- **Rotas de integração com role de sistema.** Uma role por conjunto de dados, concedida só
  a quem precisa.

## O que não fazer

| Não faça | Por quê |
|---|---|
| Desligar `ValidateLifetime` ou `ValidateIssuerSigningKey` para "resolver" um 401 | Qualquer pessoa passa a forjar token. O 401 tem causa: veja o [problemas comuns](../Problemas-comuns.md) |
| Ler o token com `ReadJwtToken` e confiar nas claims | `ReadJwtToken` não confere a assinatura |
| Usar `decodeToken` do frontend para decidir acesso | Também não confere a assinatura |
| Usar `Session:HttpOnly=false` fora da transição DEC-048 | Expõe a sessão de todos os sistemas a um XSS em qualquer um |
| Usar `Session:Secure=false` em ambiente publicado | O cookie trafega em `http` |
| Reaproveitar o `ClientId`/`ClientSecret` de outro sistema | As roles e o rastro de auditoria passam a ser do outro sistema |

## Modo legado

O modo `legacy` mantém riscos conhecidos, aceitos só durante a migração:

- o `ClientSecret` vai no bundle e é público;
- o token fica num cookie legível por qualquer script da página.

Depois de migrar para o modo `server`, gere um novo secret no SGId.

## Pontos em aberto no SGId

Encontrados ao desenhar os pacotes; ficam fora deles e foram registrados para o time do
SGId:

1. O PKCE do fluxo antigo nunca foi conferido: a troca não recebe o `code_verifier`.
2. `POST api/Colaborador/login` lê o token da Microsoft sem validar a assinatura. Confirmar
   se há outra barreira antes de emitir o código.

## Reportar um problema

Problema de segurança nos pacotes ou no SGId vai direto ao responsável pelo SGId, não em
issue pública nem em canal aberto.
