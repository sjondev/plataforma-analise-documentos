using AnaliseDocumentos.Workers.Processing;

namespace AnaliseDocumentos.UnitTests;

public sealed class AudioJobTests
{
    [Fact]
    public void Fila_do_audio_espera_mais_que_todas_as_tentativas_e_mais_que_o_padrao_de_30_min_do_RabbitMQ()
    {
        var timeout = AudioJobTiming.ConsumerTimeout(TimeSpan.FromHours(6));

        // 4 tentativas de até 6 h, mais os intervalos (15 s, 1 min e 5 min) e 15 min de folga.
        timeout.Should().Be(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(15) + TimeSpan.FromMinutes(21));
        AudioJobTiming.ConsumerTimeout(TimeSpan.FromMinutes(1)).Should().BeGreaterThan(TimeSpan.FromMinutes(20));
    }
}
