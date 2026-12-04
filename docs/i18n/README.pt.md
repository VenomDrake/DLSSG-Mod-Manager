# DLSSG Mod Manager

**Ler em:** [English](../../README.md) · [Italiano](README.it.md) · [简体中文](README.zh-Hans.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [Français](README.fr.md) · [العربية](README.ar.md) · [বাংলা](README.bn.md) · **Português** · [Русский](README.ru.md) · [اردو](README.ur.md)

**[Tutorial completo de uso: todos os botões, configurações, verificações e etapas de recuperação](USER_GUIDE.pt.md)**

Um aplicativo de desktop para Windows que acompanha o [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86), [Apex Neural Rendering](https://github.com/apex-compute/ANR) e [OptiScaler](https://github.com/optiscaler/OptiScaler): verifica o PC e o jogo, instala um pacote verificado do mod e mantém um histórico de alterações que permite recuperar o estado anterior.

## Créditos

- **Mod original:** [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86), de [sdli1995](https://github.com/sdli1995) e dos colaboradores do projeto.
- **Adaptação para RTX 20 / SM75:** [Coldwood1026](https://github.com/Coldwood1026), citado nos [avisos do projeto original](https://github.com/sdli1995/dlssg_for_sm86/blob/main/THIRD_PARTY_NOTICES.txt).
- [OptiPatcher](https://github.com/optiscaler/OptiPatcher), de seus colaboradores, usa **licença MIT**. Sua licença original é preservada junto ao plugin opcional.
- **Este gerenciador:** uma interface independente de instalação e diagnóstico. O crédito pelo mod original continua com seus autores; o gerenciador não se apropria do trabalho deles nem afirma ter aprovação oficial.

## Gerenciador estável 0.8.1

[Baixe a versão estável v0.8.1](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.1): [ZIP portátil](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Portable-win-x64.zip) · [instalador do Windows](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Setup.msi). O gerenciador é uma versão estável. **O ANR continua sendo a beta FG-V.B17 do projeto original**; o rótulo Beta refere-se à tecnologia, não a esta versão do gerenciador.

A versão **0.5.1** adiciona OptiScaler independente ao lado de SM86 e ANR.

A versão **0.5.2** adiciona um **Tutorial** interativo integrado e disponível offline, com pesquisa, um tour de oito etapas para a primeira instalação, **?** ao lado de cada configuração e ajuda contextual com **F1**.

A versão **0.6.0** adiciona **configurações avançadas FSR / XeSS e de imagem** revisadas, além do **OptiPatcher como plugin de compatibilidade opcional** para OptiScaler independente. As escolhas existentes não mudam até você aplicar as configurações; nenhum plugin é ativado automaticamente.

**0.7.0** · Após a escolha do jogo, **Recomendar para mim** sugere uma tecnologia para sua GPU e seu objetivo. As verificações que bloqueiam a instalação explicam como prosseguir.

**0.8.0** · Verifique os arquivos do mod, repare os que faltam ou volte a um backup anterior. Antes de confirmar o reparo ou a restauração, você pode ver o que acontecerá com cada arquivo.

**0.8.1** · O gerenciador verifica automaticamente os novos pacotes SM86, incluindo a versão 0.4.3. Se uma atualização precisar de análise, você ainda pode iniciar o jogo, verificar a instalação e consultar seus backups. Quando um pacote compatível está disponível, o gerenciador mostra qual versão você pode aplicar.

### Requisitos de SM86 e ANR

- Escolha **Ampliação e geração de quadros**: SM86 original (NVIDIA DLSS-G / XeSS-FG) ou **Apex Neural Rendering · Beta**. O gerenciador aceita ANR em **NVIDIA GTX 16 / RTX 20–50** e **AMD Radeon RX 5000/6000/7000/9000**; **GTX 10 / Pascal não é compatível**. O jogo deve oferecer DLSS Frame Generation nativo por **Direct3D 12 ou Vulkan**.
- Este gerenciador aceita ANR somente no **Windows 10/11 x64**; **Linux, Steam Deck e Intel Arc ficam fora do escopo suportado desta versão**. O suporte AMD foi verificado com testes automatizados, sem teste no jogo em hardware AMD. Confirme a geração real no log do jogo.
- O gerenciador escolhe **Full** sem OptiScaler ou **Addon** para uma instalação OptiScaler compatível. Os pacotes são baixados diretamente da versão oficial e verificados por SHA-256; os binários e modelos ANR e OptiScaler **não acompanham o gerenciador**. A receita ANR revisada é **FG-V.B17**; futuras receitas desconhecidas ficam bloqueadas. O gerenciador consulta o repositório oficial do ANR ao iniciar quando ANR está selecionado e sempre que você escolhe ANR. Ele baixa uma versão nova automaticamente ou informa que a versão em cache já é a mais recente. Cada jogo só é atualizado quando você clica na ação de atualização, após as verificações e o backup.
- Feche o jogo antes de instalar ou trocar. O gerenciador verifica conflitos, registra arquivos gerenciados e cria backups recuperáveis antes das alterações. Troca de provedor, desativação e restauração compartilham diário e histórico; arquivos desconhecidos ou alterados externamente são protegidos. Addon preserva o carregador OptiScaler existente. Use **Restaurar estado anterior** para desfazer uma troca.
- Comece offline em **2×**. ANR possui ajustes próprios de caminho de cálculo, luminância HDR e mudanças de cena, além de seu log; as opções exclusivas de SM86 não se aplicam. Os multiplicadores dependem do jogo. A confirmação no log é um teste inicial, não garante estabilidade prolongada. Não use nenhum provedor em jogos online protegidos por anti-cheat.

Ative **NVIDIA DLSS Frame Generation** no jogo. O seletor **2×** cinza ou bloqueado pode ser normal se esse for o único multiplicador disponível; isso não comprova que a geração esteja ativa. Jogue um pouco e leia o log em **Diagnóstico**. Para ANR, confira as avaliações de geração bem-sucedidas e os erros, não apenas “ANR carregado”. Um log parcial ou grande demais não permite confirmar a sessão inteira. Se continuar pendente, feche o jogo e leia o log novamente.

**Créditos ANR:** [Apex Compute / Apex Neural Rendering](https://github.com/apex-compute/ANR); [OptiScaler](https://github.com/optiscaler/OptiScaler) e seus colaboradores. OptiScaler usa GPL-3.0; código, binários e modelos ANR mantêm os termos de seus autores. O gerenciador não altera essas licenças. Veja a [pergunta sobre licença](https://github.com/apex-compute/ANR/issues/9).

## OptiScaler independente

**O gerenciador estável 0.8.1 inclui a integração independente do OptiScaler.**

[Baixar versão estável v0.8.1](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.1): [ZIP](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Portable-win-x64.zip) · [MSI](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Setup.msi).

O gerenciador 0.4.3 e posteriores verificam atualizações automaticamente e exibem um aviso; baixar e instalar a atualização do gerenciador exige seu consentimento. A versão 0.4.2 e anteriores podem precisar de uma atualização manual inicial devido à mudança de nome do repositório. Atualizar o gerenciador não altera os mods dos jogos.

A instalação e a recuperação foram verificadas com testes automatizados. Ainda não validamos o OptiScaler independente em uma partida real; confira o mecanismo e a qualidade visual no jogo.

Escolha **OptiScaler · Ampliação / FG** para a integração independente do [OptiScaler oficial](https://github.com/optiscaler/OptiScaler). **Este gerenciador não é um aplicativo oficial do OptiScaler.** O pacote revisado é o estável **v0.9.5**; a versão v10 nightly/master e o carregador incluído no ANR usam procedimentos diferentes.

- Ao iniciar e ao selecionar, o gerenciador verifica a versão estável oficial, baixa o pacote completo e confere SHA-256 e inventário. Versões futuras não revisadas podem ser baixadas, mas a instalação fica bloqueada. Nenhum script original é executado e os binários originais não acompanham o gerenciador.
- Selecione o executável de renderização x64 real. É necessária uma entrada DLSS, FSR ou XeSS compatível; a ampliação não exige DLSS Frame Generation nativo. Algumas integrações FSR internas não são identificáveis por arquivos: uma análise inconclusiva pede revisão sem declarar o jogo incompatível. Os requisitos dependem do mecanismo, API, GPU e driver; detectar NVIDIA, AMD ou Intel não garante todas as saídas.
- Comece com **ampliação automática e geração de quadros desativada**. Há ajustes separados para DirectX 11, DirectX 12 e Vulkan, entrada/saída FG, identidade GPU no DXGI e diagnóstico. Pressione **Insert** no jogo para todos os ajustes e o mecanismo ativo. DLSS exige NVIDIA RTX; FG tem requisitos adicionais. FSR 4 não é forçado em hardware incompatível.
- Instalar, atualizar ou trocar entre SM86, ANR e OptiScaler exige fechar o jogo e mantém um histórico de backups verificados. Carregadores externos, binários alterados e arquivos desconhecidos ficam protegidos; instalações manuais não são adotadas silenciosamente. Um addon ANR externo pode exigir restaurar primeiro sua instalação externa. Atualizar o cache não modifica jogos automaticamente.

O log OptiScaler comprova carregamento diagnóstico, **não quadros gerados nem ganho de desempenho**. Confira mecanismo ativo, estatísticas e qualidade no jogo. Use mods apenas em **jogos para um jogador offline**; o anticheat pode causar banimentos.

![Configurações do OptiScaler](../settings-optiscaler.png)

Os controles avançados FSR/XeSS abrangem atualização, modelo e predefinição interna FSR4, pipelines e memória XeSS, nitidez CAS/DA, substituição de nitidez e correção HUD OptiFG. Os padrões continuam Auto; modelos manuais e correção HUD têm verificações adicionais. OptiPatcher é opcional e separado, baixado do projeto original e instalado apenas após revisão, confirmação e backup. Um EXE reconhecido é um candidato, não garantia no jogo.

**OptiPatcher é um plugin opcional, não outro provedor.** Destina-se ao OptiScaler independente e a um nome exato de EXE de renderização revisado. O nome correspondente **não prova** que os padrões dos patches sirvam para a versão atual do jogo: o aviso permanece e é preciso testar offline. O pacote revisado **v0.42** e a **compilação rolling de 2026-11-29**, revisada separadamente, têm identidades e listas de jogos diferentes. O gerenciador verifica o pacote oficial e seu SHA-256 fixado; um download posterior sem revisão permanece bloqueado. Mantenha spoofing de GPU em **Auto ou Desativado**. Jogos exclusivamente online ou protegidos por anti-cheat continuam inadequados.

![OptiPatcher · plugin de compatibilidade opcional](../settings-optipatcher.png)



![Verificar instalação](../maintenance.png)

![Prévia do aplicativo](../screenshot.png)

![Configurações do mod ANR](../settings-anr.png)

![Tutorial interativo e tour guiado](../tutorial.png)

## Funcionalidades

- Organiza o gerenciamento de jogos, as configurações do mod, o diagnóstico e o tutorial interativo em quatro páginas claras, mantendo o fundo azul-escuro e os detalhes originais em verde-menta.
- Ao iniciar, verifica o **pacote completo da versão oficial mais recente**, antes de analisar o hardware e o jogo. Baixa automaticamente um novo pacote e informa quando o cache verificado já está atualizado.
- Compara o ID da versão, o ID do arquivo e o SHA-256, incluindo arquivos substituídos sem mudar o número da versão. O estado offline é diferenciado de “versão mais recente”.
- Verifica o Windows x64, a arquitetura GPU e os drivers conforme a tecnologia escolhida: somente NVIDIA para SM86, GPUs NVIDIA ou AMD compatíveis para ANR. SM86 exige agendamento de GPU acelerado por hardware (HAGS); sua ativação só é confirmada pelo log do runtime do jogo. O projeto ANR não especifica um requisito de HAGS.
- Aceita uma pasta de jogo ou seu EXE de renderização e encontra os jogos instalados nas bibliotecas Steam. Identifica os executáveis de renderização Unreal e permite resolver seleções ambíguas.
- Examina a arquitetura x64, a geração do runtime DLSS-G nativo, indícios de DirectX 12 / Vulkan, indicadores conhecidos de anti-cheat, carregadores existentes, processos do jogo e espaço disponível. A presença de arquivos não certifica que um jogo funcionará.
- **SM86:** Mostra o mecanismo, multiplicador, otimização, predefinição, substituição de SR, configurações de fluxo/HUD do XeSS, carregador e opções de log. **Os padrões recomendados são DLSS, 2×, otimização com saída exata e substituição de SR desativada (Off).**
- Instala ou atualiza somente após revisão e confirmação. Prepara os arquivos verificados, faz backup do estado anterior, desativa os carregadores antigos antes de alterar os arquivos do runtime e ativa o novo carregador por último.
- Oferece desativação e restauração, protege os arquivos modificados fora do gerenciador e registra um diário de recuperação para alterações interrompidas. Os backups são mantidos, incluindo arquivos extras deslocados.
- **SM86:** Lê a última sessão de jogo registrada. Para confirmar a geração real de quadros, exige a criação bem-sucedida da função NGX 11 e sua primeira avaliação.
- O diagnóstico do ANR distingue o carregamento da geração real e mostra as contagens de avaliações e erros de geração de uma sessão registrada completa.
- Exporta um relatório de diagnóstico local com os caminhos do usuário e do jogo ocultados. Não exige contas nem coleta telemetria.

## Como navegar

- **Gerenciamento de jogos:** escolha um jogo, veja o resultado de compatibilidade e use a ação principal de instalação ou atualização na parte inferior.
- **Configurações do mod:** veja todas as opções disponíveis, com os valores recomendados já selecionados.
- **Diagnóstico:** consulte todas as verificações e o registro do jogo, exporte um relatório, desative o mod ou restaure o estado anterior.
- **Tutorial:** consulte o guia completo offline, pesquise configurações, inicie o tour guiado de oito etapas ou use **? / F1** para explicações contextuais.

## Download e uso

[Baixe a versão estável v0.8.1](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.1): [ZIP portátil](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Portable-win-x64.zip) · [instalador do Windows](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.1/DLSSGModManager-Setup.msi).

Use `DLSSGModManager.exe` do pacote portátil ou execute `DLSSGModManager-Setup.msi`, que instala o programa para o usuário atual. Os binários publicados não exigem uma instalação separada de .NET, Python ou CUDA Toolkit.

> **Jogos online: risco de banimento**
>
> O uso deste mod altera os arquivos do jogo. Recomendamos fortemente usá-lo somente em jogos offline para um jogador. Os sistemas antitrapaça ou as regras do jogo podem considerá-lo uma modificação não autorizada e aplicar um banimento. Não é fornecido nenhum meio de contornar essas regras nem proteção contra banimentos.

1. Abra o gerenciador e deixe-o verificar ou baixar o pacote oficial do mod.
2. Em **Gerenciamento de jogos**, escolha um jogo Steam, uma pasta de jogo ou seu EXE de renderização.
3. Leia o painel de resultados e abra **Diagnóstico** para ver todas as verificações. Um anti-cheat detectado, um runtime não compatível, um carregador desconhecido em conflito ou o jogo em execução impedem a instalação.
4. Revise todas as opções em **Configurações do mod**. Para **SM86/ANR**, comece com **2×**; para **OptiScaler**, use **ampliação Auto e entrada/saída FG desativadas (Off/Off)**. Escolha **Instalar mod** ou **Atualizar mod** na barra de ações inferior e confirme o destino.
5. Inicie o jogo. Com **SM86/ANR**, ative **DLSS Frame Generation** nas configurações gráficas; alguns jogos exigem uma reinicialização. Com **OptiScaler**, ative um **ampliador temporal compatível** e pressione **Insert** para conferir a saída ativa; DLSS FG não é necessário para este primeiro teste de ampliação.
6. Em **Diagnóstico**, escolha **Ler registro do jogo**. Para **SM86/ANR**, confira se o recurso foi criado e se a geração realmente começou. Para **OptiScaler**, o registro informa o carregamento e os erros; confirme a saída ativa e o resultado visual na interface sobreposta **Insert**.

O gerenciador não altera HAGS nem os drivers automaticamente. Ele abre as configurações gráficas do Windows e a página apropriada de drivers NVIDIA ou AMD. Para SM86, ative HAGS e reinicie o Windows; depois confirme a ativação no log do jogo. O projeto ANR não especifica um requisito de HAGS.

## Atualizar o gerenciador

O gerenciador verifica silenciosamente suas próprias versões do GitHub em segundo plano. Um pequeno aviso aparece somente quando há uma versão estável mais recente do gerenciador; rascunhos e pré-lançamentos são ignorados.

**O repositório foi renomeado para [VenomDrake/DLSSG-Mod-Manager](https://github.com/VenomDrake/DLSSG-Mod-Manager).** Se o gerenciador **0.4.2 ou anterior** deixar de detectar atualizações após a mudança, instale **0.4.3 ou posterior** uma vez pelo MSI mais recente ou substitua o pacote portátil completo com o gerenciador fechado. Os jogos e os backups são preservados; as próximas atualizações usam o novo repositório.

Escolha **Atualizar e reiniciar** quando for conveniente, após terminar a operação atual. O gerenciador seleciona automaticamente o ZIP portátil ou o MSI adequado à instalação atual, baixa o pacote, verifica seu SHA-256 com o resumo criptográfico do arquivo da versão oficial do GitHub, fecha, instala a atualização e abre novamente. Os jogos, as configurações e os backups são mantidos. As próximas atualizações não exigem visitar o GitHub nem substituir arquivos manualmente.

**A migração de 0.1.0 para 0.2.0 exige uma única atualização manual**, pois a versão 0.1.0 não contém o atualizador. Feche a versão 0.1.0 e execute o novo MSI ou extraia o novo pacote portátil completo na pasta do aplicativo portátil, usando o mesmo tipo de pacote de antes. A partir da versão 0.2.0, as próximas atualizações do gerenciador podem ser instaladas no aplicativo.

**Correção única para instalações MSI 0.2.0/0.2.1:** a atualização MSI pelo aplicativo nessas versões pode falhar com o erro **1639** do Windows Installer ou abrir a janela de ajuda dele. Feche o gerenciador, baixe e execute **uma vez o MSI mais recente (0.2.2 ou posterior)** da versão indicada acima, mantendo a mesma pasta de instalação. Instalar o MSI 0.2.1 não corrige essa falha. Depois de instalar a versão 0.2.2, as próximas atualizações pelo aplicativo usarão o atualizador corrigido. As instalações portáteis não são afetadas por esse problema de MSI.

As atualizações do gerenciador e dos mods são independentes. Atualizar o gerenciador não altera nenhuma instalação nos jogos. Os procedimentos revisados são **SM86 0.4.1 / 0.4.2 / 0.4.3** e **ANR FG-V.B15 / FG-V.B17**.

## Compatibilidade e limitações

O gerenciador funciona no **Windows 10/11 x64**. **SM86** destina-se às GPUs **RTX 20/30** compatíveis; o procedimento revisado corresponde ao mod **0.4.1 / 0.4.2 / 0.4.3**, com driver **R580 ou mais recente** e runtime **310.9.16**. **ANR** aceita **NVIDIA GTX 16 / RTX 20–50** e **AMD Radeon RX 5000/6000/7000/9000**, exige DLSS Frame Generation nativo por **Direct3D 12 ou Vulkan** e usa o procedimento revisado **FG-V.B17**. **GTX 10 / Pascal não é compatível.** Baixar uma versão nova do projeto original não aprova seus requisitos: procedimentos desconhecidos continuam bloqueados até a atualização do gerenciador.

**SM86:** O jogo deve incluir DLSS Frame Generation nativo e ser executado com DirectX 12. O procedimento atual oferece suporte aos runtimes 310.x; gerações antigas são recusadas. Multiplicadores mais altos dependem da integração do jogo. O XeSS é limitado a 4×; DLSS 6× exige uma integração que o suporte.

No SM86 0.4.2, `[XeSSFG] UseHudless=Auto` se comporta como `0`: toda a imagem, incluindo a interface, é interpolada.

Os indicadores conhecidos de anti-cheat bloqueiam a instalação. A ausência deles não comprova que um jogo não tenha anti-cheat. Não use mods injetados em jogos online protegidos por anti-cheat.

**SM86:** Instalações manuais existentes que correspondam à versão verificada atual podem ser gerenciadas após a verificação dos hashes das DLLs. Um mod manual antigo ou desconhecido sem um registro do gerenciador é tratado como conflito, em vez de ser sobrescrito. As instalações feitas posteriormente pelo gerenciador podem ser atualizadas e restauradas usando seu inventário e seus backups. **ANR:** Uma instalação manual do ANR não gerenciada é tratada como conflito.

A primeira verificação em um log é um teste inicial, não uma garantia de estabilidade em sessões longas nem de duplicação dos FPS renderizados. Os quadros gerados exibidos e a latência dos comandos são medidas diferentes.

O gerenciador e o MSI não são assinados nesta compilação. Nenhum certificado de assinatura é importado. O pacote original 0.4.1 usa um certificado de teste autoassinado cujo nome difere daquele indicado em seu README; a origem do pacote é verificada pelo resumo criptográfico do arquivo no GitHub, e não pela confiança do Windows no editor.

## Idiomas

O inglês é o idioma de origem; também estão disponíveis italiano, chinês simplificado, hindi, espanhol, francês, árabe, bengali, português, russo e urdu. O aplicativo segue um idioma de interface do Windows compatível e permite alterá-lo. Árabe e urdu usam um layout da direita para a esquerda. Os 11 arquivos de recursos têm as mesmas chaves; a revisão das traduções pela comunidade é bem-vinda. Valores de configuração avançados e detalhes de exceções de diagnóstico podem manter seus nomes técnicos originais.

## Dados locais e recuperação

- Cache verificado de pacotes e preferência de idioma: `%LOCALAPPDATA%\DLSSGModManager`.
- Inventário do jogo: `.dlssg-manager.json` ao lado do EXE de renderização.
- Backups: `.dlssg-manager-backups` ao lado desse EXE. Mantenha essa pasta para preservar o histórico de restauração.
- O arquivo `.dlssg-manager.transaction.json` indica uma operação interrompida; a próxima instalação, restauração ou desativação a recupera antes de continuar e exige que o jogo esteja fechado.

[Instalação e backups](USER_GUIDE.pt.md#backup) · Abra **Histórico de backups** e escolha um ponto disponível pela data, operação e versão. Abra **Prévia das alterações** e confira cada adição, substituição ou remoção. Confirme se a lista corresponde ao que deseja desfazer. Voltar ao ponto anterior à primeira instalação gerenciada pode remover o mod.

Desinstalar o gerenciador pelo Windows remove o aplicativo, não os mods instalados nos jogos. Restaure os jogos afetados antes de desinstalá-lo se também quiser remover esses mods. Os backups dos jogos e o cache baixado são mantidos.

## Compilação e testes

Instale o SDK do .NET 10 no Windows x64 e execute:

```powershell
.\scripts\test.ps1
.\scripts\build.ps1
```

O script de compilação publica um aplicativo autossuficiente em um único arquivo, um ZIP portátil, um MSI e somas de verificação SHA-256 em `artifacts`. Se necessário, WiX 4.0.6 é instalado como ferramenta de compilação em `tools`. A saída não inclui DLLs baixadas do mod.

Os testes usam pacotes sintéticos e uma DLL de teste x64 inofensiva com metadados de versão. Não exigem jogos, hardware NVIDIA ou AMD nem conexão de rede. Há um teste opcional da versão online com `dotnet run --project tests/ReleaseTests -- --live`.

Para abrir uma prévia da interface em modo somente leitura sobre um jogo local:

```powershell
dotnet run --project src/DlssgManager.Desktop -- --read-only --game 'D:\Games\Example'
```

`--data-dir <path>` isola o cache e as preferências do gerenciador para testes. `--read-only` desativa alterações nos arquivos do jogo.

## Publicar seu fork

Crie um repositório público no GitHub e envie esta árvore de código-fonte. O workflow do Windows incluído compila e testa pull requests e envios à branch principal. Uma tag como `v0.8.1` também publica os binários como uma versão do GitHub usando o token do Actions do repositório. Nenhum token é salvo no código-fonte ou exigido dos usuários finais.

Consulte [CONTRIBUTING.md](../../CONTRIBUTING.md), [SECURITY.md](../../SECURITY.md) e [THIRD_PARTY_NOTICES.md](../../THIRD_PARTY_NOTICES.md). Este gerenciador independente é distribuído sob licença MIT; o material do mod original mantém seus próprios termos.
