# ⭐ KiwiRemote

Deixe uma IA (Claude, ChatGPT ou qualquer uma que aceite conectores MCP) controlar **o seu próprio** celular Android ou PC Windows. Também dá para controlar o celular pelo PC e o PC pelo celular.

- **Android:** `KiwiRemote-1.0.N.apk` (Android 11 ou mais novo)
- **Windows:** `KiwiRemote.exe` (Windows 10/11, não precisa instalar)
- **Ponte:** `relay/` roda na Vercel em https://kiwiremote-relay.vercel.app

Baixe sempre a versão mais nova em **Releases**.

## Como funciona

Cada aparelho gera um endereço secreto: `https://kiwiremote-relay.vercel.app/mcp/<código>`. Você cola esse endereço na sua IA como conector MCP personalizado. A IA manda comandos (ver a tela, tocar, deslizar, digitar, apertar teclas, abrir apps) e o app executa no aparelho.

**Quem tem o endereço controla o aparelho.** Não compartilhe. Se vazar, use "Gerar endereço novo" no app.

Enquanto o controle estiver ligado, uma **bolinha de vidro com a estrela amarela** fica na tela. Quando alguém está controlando:

- um **cursor colorido** com o nome de quem controla mostra onde cada toque ou clique acontece;
- um **aviso no topo** diz quem é: "A IA está controlando seu dispositivo" ou "Claude está controlando seu dispositivo";
- a bolinha ganha um anel girando na mesma cor.

A IA escolhe o próprio nome e cor com `set_identity`. Se não escolher, fica amarelo e "A IA".

Para parar tudo:

- segure a bolinha por 1 segundo, ou
- toque em **PARAR TUDO** no app ou na notificação (Android), ou
- use o ícone perto do relógio ou **Ctrl+Alt+K** (Windows).

Nada acontece até você tocar em **Ligar o controle remoto**.

## Android: instalar e configurar

1. Baixe o APK no celular e instale (permita "instalar apps desconhecidos" para o navegador, se o Android pedir).
2. Abra o KiwiRemote e siga os passos da tela:
   1. **Notificações:** permitir (a notificação fixa mantém o app vivo).
   2. **Configurações restritas (Android 13+):** como o app veio de fora da Play Store, o Android bloqueia a acessibilidade. Toque no botão do passo 2a, que abre a página do app; toque nos **⋮** (três pontinhos) no canto de cima e em **Permitir configurações restritas**. Em alguns celulares esse menu só aparece depois de você tentar ligar a acessibilidade uma vez.
   3. **Acessibilidade:** ligue **KiwiRemote** (é o que deixa tocar, deslizar, digitar e ver a tela).
   4. **Bateria:** permita rodar sem restrição, para o Android não fechar o app.
3. Toque em **Ligar o controle remoto**. A bolinha da estrela aparece.
4. Copie o **Endereço MCP** e cole na sua IA.

## Windows

1. Baixe `KiwiRemote.exe` e abra. Como o arquivo não é assinado, o Windows SmartScreen pode avisar: clique em **Mais informações → Executar assim mesmo**.
2. Clique em **Ligar o controle remoto**, copie o **Endereço MCP** e cole na sua IA.
3. Fechar a janela deixa o KiwiRemote perto do relógio. Para fechar de vez: botão direito no ícone → **Sair**.

## Controlar um aparelho pelo outro

Por código (dois aparelhos seus):

1. Deixe os dois ligados no KiwiRemote.
2. Num deles toque em **Mostrar código** (vale 10 minutos, uma vez só).
3. No outro, toque em **Digitar código**.
4. Em **Seus outros aparelhos**, toque em **Controlar** para ver e mexer na tela do outro.

Depois de vinculados, o endereço MCP de qualquer um dos dois também alcança o outro: a IA usa `list_devices` e escolhe com o parâmetro `device`.

Por endereço (você mesmo, sem IA):

1. No aparelho que vai ser controlado, copie o **Endereço MCP**.
2. No outro, toque em **Conectar colando um endereço MCP** (Windows: **Conectar por endereço**) e cole.
3. Toque em **Controlar**. No aparelho controlado aparece "<seu nome> está controlando seu dispositivo", com o cursor azul.

Esse jeito vale só para quem colou: a IA do outro endereço não ganha acesso. Use só o endereço de um aparelho seu, ou de alguém que deixou.

## Ferramentas que a IA recebe

`set_identity`, `list_devices`, `device_info`, `screenshot`, `get_ui`, `tap`, `swipe`, `scroll`, `type_text`, `press_key`, `open_app`, `open_url`, `list_apps`, `wait_for`, `clipboard_set`, `clipboard_get`, `mouse_move`, `wait` e `batch` (até 20 passos numa chamada só).

As ações aceitam `screenshot: true` para já devolver a tela nova, sem outra chamada. No Windows, `tap` com `text` acha o botão pelo nome na janela em foco.

## Limites

- iPhone não é possível (a Apple não permite esse tipo de controle).
- A tela do celular precisa estar ligada e desbloqueada para a IA agir. Telas protegidas (apps de banco, senhas) aparecem pretas no screenshot.
- Quando ninguém usa, o app consulta a ponte a cada 10 s, então o primeiro comando pode demorar até ~10 s. Depois disso fica rápido.
- Windows: só o monitor principal é visto e controlado, e janelas abertas como administrador não aceitam cliques do KiwiRemote.
- A ponte usa o plano grátis da Vercel; o uso pesado e contínuo pode bater nos limites do plano.
