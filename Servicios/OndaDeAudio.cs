namespace MiApp.Servicios;

/// <summary>Resume un PCM de 16 bits en unas pocas barras (0 a 1) para dibujar su onda.</summary>
public static class OndaDeAudio
{
    public static float[] Leer(string rutaPcm, int barras)
    {
        var picos = new float[barras];
        using var archivo = new FileStream(rutaPcm, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        long muestras = archivo.Length / 2;
        if (muestras == 0)
        {
            return picos;
        }

        var bufer = new byte[1 << 16];
        long indice = 0;
        int leidos;
        while ((leidos = archivo.ReadAtLeast(bufer, bufer.Length, throwOnEndOfStream: false)) > 1)
        {
            for (int i = 0; i + 1 < leidos; i += 2, indice++)
            {
                float valor = Math.Abs((short)(bufer[i] | (bufer[i + 1] << 8)) / 32768f);
                int barra = (int)Math.Min(barras - 1, indice * barras / muestras);
                if (valor > picos[barra])
                {
                    picos[barra] = valor;
                }
            }
        }

        float maximo = picos.Max();
        if (maximo > 0.001f)
        {
            for (int i = 0; i < barras; i++)
            {
                picos[i] /= maximo;
            }
        }

        return picos;
    }
}
