# PathGuard

PathGuard é um aplicativo WPF para Windows que captura, compara e restaura variáveis de ambiente, incluindo o `PATH`.

## Recursos

- Snapshots manuais do ambiente do usuário ou da máquina
- Histórico local em SQLite
- Comparação entre snapshots
- Adições, remoções e movimentações no `PATH`
- Restauração de um snapshot anterior com confirmação
- Captura sem alterações no sistema

## Requisitos

- Windows 10 ou posterior
- .NET 10 Desktop Runtime
- Visual Studio 2022/2026 com carga de trabalho de desenvolvimento para desktop .NET

## Executar

```powershell
dotnet run --project .\PathGuard.App\PathGuard.App.csproj
```

## Testes

```powershell
dotnet test .\PathGuard.Core.Tests\PathGuard.Core.Tests.csproj
```

## Restauração

A restauração do ambiente do usuário não exige privilégios administrativos. Para restaurar o ambiente da máquina, execute o aplicativo como administrador.

O Windows informa alterações de ambiente aos processos apenas pela mensagem `WM_SETTINGCHANGE`. Aplicações abertas podem precisar ser fechadas e reabertas.

## Segurança

Valores de variáveis e hashes de snapshots são protegidos no banco local com DPAPI do Windows, vinculados à conta atual. Snapshots antigos em texto puro são migrados automaticamente na inicialização. Use a mesma conta do Windows para acessar e restaurar o histórico; outra conta não poderá descriptografá-lo.

Valores sensíveis são ocultos na interface por padrão. A opção de exibição revela esses valores na janela até ser desmarcada. O aplicativo não envia dados para serviços externos. Valores restaurados são gravados diretamente no Registro do Windows.

## Licença

Este projeto está licenciado sob a licença MIT. Consulte `LICENSE`.
