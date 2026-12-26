namespace AnaliseDocumentos.Application.Privacy;

/// <summary>
/// Texto do termo do modo sigiloso. Ao mudar o texto, suba <see cref="Version"/>: quem aceitou a versão anterior
/// precisa aceitar de novo antes de abrir um documento sigiloso. Cada item de lista fica numa linha só (os apps
/// mostram o texto com um Markdown simples, que não junta linhas quebradas).
/// </summary>
public static class ConfidentialModeTerm
{
    public const string Key = "modo-sigiloso";

    public const int Version = 1;

    public const string Title = "Termo do modo sigiloso";

    public const string Text = """
        O modo sigiloso serve para ler e ouvir um PDF que não pode sair deste aparelho.

        **Como funciona**

        - O PDF é aberto direto do seu aparelho. Ele não é enviado ao servidor e não fica guardado na sua conta.
        - Como o documento não chega ao servidor, ficam bloqueados: análise e chat com IA, busca, destaques, estudo, áudio em MP3 e exportação.
        - O "Ouvir" usa só as vozes instaladas no aparelho. Vozes que dependem de internet não aparecem neste modo.
        - Ao fechar o documento (ou a aba, no navegador), nada dele fica guardado pelo app. Para ler de novo, escolha o arquivo outra vez.

        **Limites que você precisa conhecer**

        - No navegador, não é possível impedir capturas de tela nem gravação da tela.
        - No app Android, capturas e gravação de tela ficam bloqueadas enquanto o documento está aberto.
        - No app do iPhone, não é possível bloquear; o app avisa quando detecta uma captura ou gravação de tela.
        - O modo sigiloso não protege contra programas maliciosos instalados no aparelho, nem contra quem tem acesso ao aparelho desbloqueado. Use um aparelho pessoal, com bloqueio de tela.

        **Responsabilidade**

        - Você declara que tem autorização para ler o documento e que vai seguir as regras de sigilo que se aplicam a ele.
        - A plataforma grava só o seu aceite deste termo: a versão, a data e o navegador ou aparelho usado. O nome e o conteúdo do documento não são gravados.
        """;
}
