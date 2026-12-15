# TapaDelay · by revmpt

Delay na live **sem fechar o OBS, sem encerrar a transmissão e sem congelar a imagem**.
Liga, muda e tira o delay no meio da live com um clique (ou um botão do Stream Deck).

- 🎯 **Qualidade intacta**: repassa o que o OBS já codificou, byte por byte. Mesmo bitrate, resolução, encoder e áudio.
- 🎮 **Zero input lag**: não mexe no jogo, na GPU nem no encoder. É só um repasse de rede.
- ⏪ **Sem congelar**: ativar o delay volta a live alguns segundos no tempo (uma travadinha de menos de 1 s). Tirar o delay pula direto pro ao vivo.
- 📡 **Multistream**: Twitch, Kick, YouTube e servidor personalizado, ao mesmo tempo.
- ⌨️ **Atalhos globais**: funcionam com o jogo aberto e em qualquer Stream Deck (Fifine D6, Elgato...).
- 🧩 **Painel dentro do OBS** (dock) e janela própria, tudo em português.

## Como usar

1. Abra o `TapaDelay.exe`. Fechar a janela (X) fecha o app; se você estiver ao vivo, ele avisa antes.
2. No OBS, abra **Configurações → Transmissão**, escolha **Serviço: Personalizado…** e coloque:
   - Servidor: `rtmp://127.0.0.1:1935/live`
   - Chave: a sua chave da Twitch (ela continua só no OBS)
3. Em **Configurações → Saída**, deixe o **Intervalo de quadro-chave em 1 s** (ou 2 s).
4. (Opcional) Em **Docks → Docks personalizados de navegador**, crie o dock `TapaDelay` com a URL `http://127.0.0.1:4777/?dock`.
5. Clique em **Iniciar transmissão** no OBS, como sempre. O TapaDelay entra junto, sem delay.
6. Escolha o tempo (15 s, 30 s, 45 s ou 1 min) e use **Adicionar delay** / **Tirar delay**.

Kick, YouTube e servidores personalizados são configurados na aba **Plataformas** do painel. As chaves ficam salvas criptografadas no seu usuário do Windows (DPAPI) e nunca saem do seu PC.

## Atalhos padrão

| Ação | Atalho |
|---|---|
| Adicionar delay (no tempo escolhido) | `Ctrl+Alt+D` |
| Tirar delay | `Ctrl+Alt+L` |

Dá pra trocar todos eles na aba **Atalhos**.

## Memória

O TapaDelay guarda na RAM só o necessário pro tempo escolhido (+3 s de folga). A 10 Mb/s:
15 s ≈ 25 MB · 30 s ≈ 40 MB · 45 s ≈ 60 MB · 1 min ≈ 80 MB.

Se você trocar pra um tempo maior e clicar em **Adicionar delay** logo em seguida, o botão mostra uma contagem ("Preparando…") e o delay entra sozinho quando a memória tiver esse tempo guardado. A live nunca congela.

## Limitações

- Com servidor personalizado, o OBS não oferece a *faixa de VOD da Twitch* nem o *Enhanced Broadcasting*.
- Se você fechar o TapaDelay durante a live, ela cai em todas as plataformas (o app avisa antes).
- Ao encerrar a live no OBS com delay ligado, o que ainda está no delay termina de ir ao ar e só depois a live acaba.

## Atualizações

O TapaDelay procura versão nova nos [Releases](../../releases) deste repositório, ao abrir e a cada 6 horas. Ele baixa em segundo plano, confere o arquivo (tamanho e SHA-256) e só instala quando **não** tem live rolando. Dá pra desligar em **Configurações → Atualizar sozinho**.

Pra publicar uma versão nova: mude `Version` em `src/App.cs`, faça o commit e crie a tag (`git tag v1.0.1` e depois `git push origin v1.0.1`). O GitHub Actions roda os testes, compila e cria o Release com o `TapaDelay.exe`.

## Compilar

Precisa só do Windows 10/11 (o compilador C# do .NET Framework 4.8 já vem nele):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

O `.exe` sai em `dist\TapaDelay.exe`. Teste automático do motor de delay (live simulada, sem internet):

```powershell
powershell -ExecutionPolicy Bypass -File tools\teste.ps1
```

## Como funciona

```
OBS ──RTMP──► TapaDelay (127.0.0.1:1935) ──► Twitch
               buffer na RAM              ├─► Kick
               (pacotes já codificados)   └─► YouTube
```

Cada plataforma tem um cursor no buffer. Pra ativar o delay, o cursor volta até o quadro-chave de N segundos atrás. Pra tirar, pula pro quadro-chave mais recente. Os timestamps são reescritos pra saída continuar contínua, e os dados do codec são reenviados a cada salto.

## Licença

MIT. Veja [LICENSE](LICENSE).
