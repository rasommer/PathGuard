# PathGuard

**PathGuard** é um aplicativo desktop para Windows que faz backup, compara e restaura seletivamente variáveis de ambiente, incluindo os valores de `PATH` do usuário e da máquina.

> O PathGuard ainda está em estágio inicial de MVP. As capturas são manuais; o aplicativo não monitora alterações em segundo plano nem cria snapshots automaticamente.

[Read in English](README.md)

## O que o aplicativo faz

- Captura um snapshot das variáveis de ambiente do usuário atual ou da máquina.
- Armazena o histórico de snapshots em um banco SQLite local.
- Compara snapshots, mostrando entradas adicionadas, removidas e movidas no `PATH`, além de mudanças nas demais variáveis.
- Compara um snapshot selecionado com o ambiente atual, mostrando o status de cada variável e oferecendo um filtro para exibir somente diferenças. É possível selecionar variáveis para restaurar do snapshot ou selecionar variáveis existentes apenas no ambiente atual para removê-las.
- Mostra as mudanças no `PATH` uma entrada por linha, incluindo entradas adicionadas, removidas ou movidas.
- Pede confirmação antes de gravar alterações no Registro do Windows. Antes de aplicar a seleção, cria automaticamente um snapshot do estado atual, que poderá ser restaurado depois.
- Oculta por padrão, na interface e no diff, valores de variáveis com nomes que parecem conter credenciais; há uma opção explícita para exibi-los.
- Exporta e importa o histórico em um arquivo protegido por senha e criptografado com AES-GCM.

Capturar um snapshot apenas lê o ambiente e salva os dados localmente. A captura não altera o Registro. A restauração modifica somente as variáveis selecionadas; ela não substitui o ambiente inteiro.

## Requisitos

- Windows 10 ou posterior
- SDK do .NET 10 para compilar e executar a partir do código-fonte (uma versão publicada dependente do framework requer o .NET 10 Desktop Runtime)
- Visual Studio 2022 ou posterior com a carga de trabalho **Desenvolvimento para desktop com .NET**, ou o SDK do .NET e linha de comando

## Executar

Na raiz do repositório:

```powershell
dotnet run --project .\PathGuard.App\PathGuard.App.csproj
```

No Visual Studio, defina **PathGuard.App** como projeto de inicialização e pressione **F5** ou **Ctrl+F5**. `PathGuard.Core` é uma biblioteca de classes e não pode ser iniciada diretamente.

## Compilar e testar

```powershell
dotnet build .\PathGuard.sln --configuration Release
dotnet test .\PathGuard.Core.Tests\PathGuard.Core.Tests.csproj --configuration Release
```

## Capturar snapshots e restaurar variáveis

1. Escolha **Usuário** ou **Máquina** e clique em **Capturar agora**.
2. Faça a alteração desejada nas variáveis do Windows e capture novamente para comparar o novo snapshot com o anterior.
3. Selecione um snapshot e abra a aba **Variáveis**. A tabela compara esse snapshot com os valores atuais do Registro.
4. Use a coluna de status ou o filtro **Somente diferenças** para encontrar alterações. Selecione uma ou mais linhas e clique em **Aplicar seleção**. Linhas presentes no snapshot são restauradas; linhas que existem somente no ambiente atual são removidas.
5. Confira o diálogo de confirmação, que lista as entradas individuais do `PATH` que serão alteradas. Antes de aplicar a seleção, o PathGuard salva o estado atual em um novo snapshot.

Use **Exportar backup** para salvar o histórico em um arquivo `.pgbackup` protegido por senha e **Importar backup** para adicionar snapshots de um arquivo. A senha deve ter pelo menos 12 caracteres; guarde-a separadamente, pois não é possível recuperá-la. Os arquivos usam criptografia AES-GCM e derivação de chave PBKDF2-SHA256.

A restauração de variáveis do usuário normalmente não exige elevação. Alterar variáveis da máquina geralmente exige executar o PathGuard como administrador. O Windows notifica os processos sobre alterações no ambiente, mas pode ser necessário reiniciar aplicativos já abertos para que eles as recebam.

## Dados e segurança

- O banco de histórico fica em `%LOCALAPPDATA%\PathGuard\history.db`.
- Valores das variáveis de ambiente e hashes do conteúdo dos snapshots são protegidos em repouso com DPAPI do Windows, vinculada ao usuário atual. O histórico antigo em texto puro é migrado quando o aplicativo inicializa o banco.
- Use a mesma conta do Windows para ler e restaurar esse histórico. Em condições normais, outra conta ou outro computador não consegue descriptografar os dados protegidos por DPAPI.
- Nomes de variáveis associados a credenciais e credenciais reconhecíveis embutidas em URLs ou strings de conexão são ocultados por padrão na interface e no diff. A opção de exibição mostra os valores na tela até ser desativada; a detecção é aproximada e pode não encontrar todos os segredos.
- A DPAPI protege os valores no banco local, mas ele não é um contêiner totalmente criptografado. Arquivos `.pgbackup` exportados são protegidos separadamente pela senha escolhida. Proteja sua conta do Windows e não compartilhe capturas de tela ou arquivos do banco que contenham dados do ambiente.
- O PathGuard não envia snapshots a serviços externos. A restauração grava os valores selecionados diretamente no Registro do Windows.

## Estrutura do repositório

- `PathGuard.App` — interface WPF, acesso ao Registro do Windows e integração com DPAPI.
- `PathGuard.Core` — modelos de snapshots, lógica de comparação e planejamento da restauração, e armazenamento do histórico SQLite.
- `PathGuard.Core.Tests` — testes unitários e de armazenamento.
- `.github/workflows/build.yml` — workflow de build e testes no GitHub Actions.

## Licença

O PathGuard está licenciado sob a licença MIT. Consulte [LICENSE](LICENSE).
