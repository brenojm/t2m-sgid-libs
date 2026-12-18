# Cadastro do sistema no SGId

Antes de qualquer código, o sistema precisa existir no SGId de **cada ambiente** (dev,
homologação, produção). Sem cadastro não há `ClientId`, e sem roles cadastradas o token
não traz permissão nenhuma.

## Quem pode fazer

| Ação | Role necessária no SGId |
|---|---|
| Criar sistema e roles | `SGID_DEV` ou `SGID_ADMIN` |
| Editar sistema, gerar novo secret, ativar ou desativar | `SGID_ADMIN` |
| Atribuir role a colaborador | `SGID_DEV` ou `SGID_ADMIN` |
| Conceder role de sistema a outro sistema (M2M) | `SGID_ADMIN` |

Se você não tem essas roles, abra o pedido com o checklist do fim desta página.

## 1. Criar o sistema

Na tela **Sistemas** do SGId, crie o sistema com:

| Campo | Obrigatório | Valor |
|---|:---:|---|
| Nome do aplicativo | sim | Nome curto, sem espaço, ex. `SGA`. O SGId grava em maiúsculas, e ele vira o prefixo de todas as roles. Não dá para repetir no mesmo ambiente |
| URL de retorno | sim | Endereço do **frontend** seguido de `/callback`, ex. `https://sga-dev.t2mlab.com/callback` |
| Status | sim | Ativo. Com o sistema inativo, as roles dele somem dos tokens de usuário e o SGId recusa o token de sistema (M2M) |
| URL do logotipo | não | Aparece na tela de login do SGId |

O SGId cria junto duas roles de usuário:

- `{SISTEMA}_COLABORADOR`: a role padrão, que o SGId atribui sozinho a todo colaborador no
  login. Na prática, todo colaborador da T2M passa a ter acesso básico ao sistema;
- `{SISTEMA}_ADMIN`: a role administrativa.

### URL de retorno

- É **uma por cadastro**. O SGId sempre devolve o navegador para ela; a aplicação não
  escolhe outra na hora do login.
- O caminho é `/callback` no **frontend**, não na API. Os pacotes esperam esse caminho.
- Para desenvolver na sua máquina, use o [SGId falso](Referencia/Desenvolvimento-local.md). O
  SGId de dev devolveria o navegador para o endereço de dev, não para `localhost`.

## 2. Guardar as credenciais

Ao salvar, o SGId mostra:

| Credencial | Onde vai | Segredo? |
|---|---|:---:|
| **Client ID** (GUID) | `SGId:ClientId` | não |
| **Client Secret** (GUID) | `SGId:ClientSecret` | **sim** |

> O Client Secret aparece **uma única vez**. O SGId guarda só o hash e, depois, uma dica
> com o começo do valor, para você saber qual secret está em uso. Perdeu? Gere outro na
> tela do sistema. O secret anterior para de funcionar na hora, então atualize a
> configuração de todos os ambientes que o usam antes de gerar.

Guarde o secret direto no cofre do ambiente (variável secreta do pipeline, Key Vault ou
`dotnet user-secrets` na sua máquina). Nunca no `appsettings.json` do repositório, nem em
`.env` de frontend.

Peça também, para o ambiente:

| Item | Chave | Exemplo de dev |
|---|---|---|
| Chave pública RSA do SGId | `SGId:PublicKey` | base64, sem as linhas `-----BEGIN…` |
| Raiz da API do SGId | `SGId:ApiBaseUrl` | `https://apisd.t2mlab.com/api.sgid-dev` |
| Endereço do frontend do SGId | `SGId:LoginUrl` | `https://sgid-dev.t2mlab.com` |

A chave pública **não é segredo**, mas é diferente em cada ambiente. Chave de outro
ambiente faz toda requisição responder 401.

## 3. Cadastrar as roles

Toda role que o código usa em `[Authorize(Roles = …)]` ou na guarda do frontend precisa
existir no SGId. Role usada no código e não cadastrada nunca aparece no token, e o acesso é
negado sem mensagem de erro clara.

Na tela **Roles**, escolha o sistema e o tipo:

| Tipo | Você digita | Nome final | Para quê |
|---|---|---|---|
| Usuário | `GESTOR` | `SGA_GESTOR` | Perfis de colaborador |
| Sistema | `USUARIOS_READ` | `SGA_SYS_USUARIOS_READ` | Liberar uma rota de integração para outro sistema |

A tela mostra o nome final antes de salvar. Use exatamente esse texto no código. Uma boa
prática é manter as roles numa constante única do sistema:

```csharp
public static class SgaRoles
{
    public const string Colaborador = "SGA_COLABORADOR";
    public const string Gestor = "SGA_GESTOR";
    public const string Admin = "SGA_ADMIN";
}
```

Nome de role é único entre **todos** os sistemas do ambiente.

## 4. Atribuir roles aos colaboradores

Na tela **Roles** → **Atribuições**, vincule cada colaborador às roles de usuário. A
mudança vale no próximo token: o usuário precisa sair e entrar de novo, ou esperar o token
atual vencer (até 1 hora).

## 5. Integração entre sistemas (M2M)

Só se o sistema chama a API de outro sistema, ou se outro sistema chama a dele.

**Se o seu sistema consome** (ex.: o SGA lê usuários do DataCore):

1. Descubra a role da rota no provedor. As do DataCore e do SGId estão em
   [Personalizar](Personalizar.md#rotas-de-integração-existentes).
2. Peça a um `SGID_ADMIN` a concessão, na tela **Roles** → **Concessões**:
   provedor `DATACORE` → role `DATACORE_SYS_USUARIOS_READ` → consumidor `SGA`.

Sem a concessão, o token de sistema é emitido sem a role e o provedor responde 403.

**Se o seu sistema provê** uma rota de integração:

1. Crie a role de tipo **Sistema** (passo 3).
2. Proteja a rota com ela, em `api/v1/integracoes/...`. Veja
   [Personalizar](Personalizar.md#prover-uma-rota-de-integração).
3. Publique a rota e a role nesta wiki, para os consumidores pedirem a concessão.

O consumidor usa o **mesmo** `ClientId` e `ClientSecret` do login. Não existe credencial
separada por provedor.

## 6. Levar o cadastro para outro ambiente

A tela do sistema tem **Exportar** e **Importar**. A exportação leva nome, URL de retorno,
status e roles; a importação cria o sistema no outro ambiente com **novo Client ID e novo
Client Secret** (mostrado uma vez, como na criação). Ajuste a URL de retorno na
importação.

Não vão junto: as atribuições de colaboradores e as concessões M2M. Refaça as duas no
ambiente de destino.

Por isso, **cada ambiente tem o seu `ClientId`**. Ele nunca é o mesmo entre dev e produção.

## Checklist para o pedido

Copie no chamado, um por ambiente:

```text
Sistema: ____________          Ambiente: dev | hml | prod
URL de retorno: https://____________/callback
Roles de usuário (além de COLABORADOR e ADMIN): ____________
Roles de sistema (se o sistema provê integração): ____________
Concessões (se consome): provedor ______ role ______
Colaboradores e roles iniciais: ____________

Receber de volta:
[ ] Client ID
[ ] Client Secret (entregue pelo cofre, nunca por chat ou e-mail)
[ ] Chave pública do SGId do ambiente
[ ] SGId:ApiBaseUrl e SGId:LoginUrl do ambiente
```
