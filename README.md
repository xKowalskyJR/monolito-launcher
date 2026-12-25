# Monólito

Launcher de jogos em tela cheia, no estilo da tela inicial do PS5. Alt+Tab volta para o PC normalmente.

## Abrir
Dois cliques em **`Abrir Monolito.cmd`**.

## Cadastrar um jogo
Jogos da Steam e da Epic aparecem sozinhos. Para os outros: último quadrado da fileira (Biblioteca) → **Cadastrar jogo** → escolher o `.exe` ou atalho. As capas aparecem sozinhas quando o nome bate; se não, escolha o jogo nos resultados logo abaixo, ou use imagens suas.

## Capas
No jogo, **Opções → Buscar capas na internet** mostra os resultados para você escolher. Sem chave, vêm da PlayStation Store (ícone quadrado e fundo) e da loja da Steam.
Para capas quadradas e jogos que não estão na Steam, crie uma chave gratuita em [steamgriddb.com](https://www.steamgriddb.com/profile/preferences/api) e cole em **Configurações**. Ela fica guardada só neste PC.

## Perfil
Clique na bolinha ao lado do relógio para trocar foto, nome, frase e cor.

Se escolher **fechar o launcher ao abrir um jogo**, o tempo jogado de jogos fora da Steam deixa de ser contado.

## Controles
| Ação | PS / Xbox | Teclado |
|---|---|---|
| Navegar | direcional / analógico | setas |
| Confirmar | ✕ / A | Enter |
| Voltar | ○ / B | Esc |
| Buscar | □ / X | F |
| Opções | △ / Y | O |
| Central (desligar, área de trabalho, fechar) | PS ou Share | Home |
| Confirmar / navegar no touchpad | clicar / deslizar o dedo | — |
| Trazer o launcher de volta | segurar PS por 1 s | Ctrl+Alt+Home |

Com o controle Xbox, o botão Guide costuma abrir a Xbox Game Bar; use o botão View (dois quadradinhos).

## Controle
DualSense, DualShock 4 e Xbox são lidos direto pelo Windows e os ícones na tela mudam sozinhos.
Com o DualSense por Bluetooth o launcher liga o modo completo (necessário para o touchpad); se algum jogo antigo não reconhecer o controle depois disso, desligue e ligue o controle.

## Atualizar
Ao abrir, o launcher procura versão nova; se houver, mostra a barra de progresso, atualiza e reabre. Dá para desligar em **Configurações → Atualizar sozinho ao abrir**, e procurar na hora em **Procurar atualização**. A versão portátil (zip) baixa o pacote da última release, confere o SHA-256 e troca os arquivos; como o repositório é privado, ela usa o login do GitHub que o git guarda no PC.

### Depois de mexer no código
Depois de qualquer mudança no código, feche o launcher e rode:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Ele compila, roda o autoteste (a tela do launcher aparece sozinha por cerca de um minuto) e atualiza a pasta `dist`.
Voltar para uma versão anterior: `git checkout v0.3.0` e rodar o `build.ps1`.

## Onde ficam seus dados
`%LOCALAPPDATA%\MonolitoLauncher`: lista de jogos, configurações e capas. Atualizar o programa não apaga nada.

## Precisa de
Windows 10 ou 11, WebView2 (já vem no Windows 11) e o .NET 9 (já instalado neste PC).
