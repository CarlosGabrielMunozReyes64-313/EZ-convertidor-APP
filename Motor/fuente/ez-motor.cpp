// EZ Convertidor - motor local de voz a texto, sobre whisper.cpp (MIT).
// Uso: ez-motor <carpeta-del-modelo> <audio.pcm> <idioma|auto> <hilos>
// audio.pcm: PCM de 16 bits, mono, 16 kHz, sin cabecera.
// Salida (UTF-8, una orden por linea):
//   L <idioma>            idioma detectado
//   P <0-100>             progreso
//   S <ini_ms> <fin_ms> <texto>
//   OK                    fin correcto
// El modelo va partido en ez-modelo.001, .002, ... y se lee como un solo flujo.
#include "whisper.h"
#include <cstdio>
#include <cstdlib>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#include <windows.h>
#endif
namespace fs = std::filesystem;

struct Partes {
    std::vector<fs::path> rutas;
    size_t i = 0;
    std::ifstream f;
    bool fin = false;
    bool abrir() {
        f.close(); f.clear();
        if (i >= rutas.size()) { fin = true; return false; }
        f.open(rutas[i++], std::ios::binary);
        if (!f) { fin = true; return false; }
        return true;
    }
};
static size_t leer(void * ctx, void * out, size_t n) {
    auto & p = *(Partes *) ctx; size_t hecho = 0;
    while (hecho < n && !p.fin) {
        p.f.read((char *) out + hecho, (std::streamsize)(n - hecho));
        hecho += (size_t) p.f.gcount();
        if (hecho < n) p.abrir();
    }
    return hecho;
}
static bool es_fin(void * ctx) {
    auto & p = *(Partes *) ctx;
    while (!p.fin && p.f.peek() == EOF) p.abrir();
    return p.fin;
}
static void cerrar(void * ctx) { ((Partes *) ctx)->f.close(); }

static void al_segmento(whisper_context * c, whisper_state * s, int nuevos, void * ud) {
    bool & idioma = *(bool *) ud;
    if (!idioma) { printf("L %s\n", whisper_lang_str(whisper_full_lang_id_from_state(s))); idioma = true; }
    const int n = whisper_full_n_segments_from_state(s);
    for (int i = n - nuevos; i < n; i++) {
        std::string t = whisper_full_get_segment_text_from_state(s, i);
        for (char & ch : t) if (ch == '\n' || ch == '\r') ch = ' ';
        printf("S %lld %lld %s\n", (long long) whisper_full_get_segment_t0_from_state(s, i) * 10,
               (long long) whisper_full_get_segment_t1_from_state(s, i) * 10, t.c_str());
    }
    fflush(stdout); (void) c;
}
static void al_progreso(whisper_context *, whisper_state *, int p, void *) { printf("P %d\n", p); fflush(stdout); }

static int ejecutar(const fs::path & carpeta, const fs::path & audio, const std::string & idioma, int hilos) {
    Partes partes;
    for (int i = 1; i < 1000; i++) {
        char ext[8]; snprintf(ext, sizeof ext, ".%03d", i);
        fs::path r = carpeta / (std::string("ez-modelo") + ext);
        if (!fs::exists(r)) break;
        partes.rutas.push_back(r);
    }
    if (partes.rutas.empty() || !partes.abrir()) { fprintf(stderr, "ERROR modelo no encontrado\n"); return 3; }

    std::vector<float> pcm;
    {
        std::ifstream f(audio, std::ios::binary | std::ios::ate);
        if (!f) { fprintf(stderr, "ERROR no se pudo abrir el audio\n"); return 4; }
        const size_t n = (size_t) f.tellg() / 2; f.seekg(0);
        pcm.resize(n);
        std::vector<int16_t> b(1 << 16);
        for (size_t o = 0; o < n;) {
            const size_t k = std::min(b.size(), n - o);
            f.read((char *) b.data(), (std::streamsize)(k * 2));
            for (size_t j = 0; j < k; j++) pcm[o + j] = b[j] / 32768.0f;
            o += k;
        }
    }
    if (pcm.empty()) { fprintf(stderr, "ERROR audio vacio\n"); return 5; }
    if (pcm.size() < 32000) pcm.resize(32000, 0.0f);   // whisper necesita algo mas de 1 s

    whisper_model_loader l{ &partes, leer, es_fin, cerrar };
    auto cp = whisper_context_default_params(); cp.use_gpu = false;
    whisper_context * ctx = whisper_init_with_params(&l, cp);
    if (!ctx) { fprintf(stderr, "ERROR modelo danado o memoria insuficiente\n"); return 6; }

    auto p = whisper_full_default_params(WHISPER_SAMPLING_BEAM_SEARCH);
    p.beam_search.beam_size = 5;
    p.n_threads = hilos;
    p.language = idioma.c_str();
    p.print_progress = p.print_realtime = p.print_timestamps = p.print_special = false;
    p.suppress_nst = true;
    bool dicho = false;
    p.new_segment_callback = al_segmento; p.new_segment_callback_user_data = &dicho;
    p.progress_callback = al_progreso;
    const int r = whisper_full(ctx, p, pcm.data(), (int) pcm.size());
    whisper_free(ctx);
    if (r != 0) { fprintf(stderr, "ERROR fallo la transcripcion (%d)\n", r); return 7; }
    printf("OK\n"); fflush(stdout);
    return 0;
}

#ifdef _WIN32
int wmain(int argc, wchar_t ** argv) {
    _setmode(_fileno(stdout), _O_BINARY);
    if (argc < 5) return 2;
    std::string id; for (wchar_t * c = argv[3]; *c; c++) id += (char) *c;
    return ejecutar(argv[1], argv[2], id, std::max(1, _wtoi(argv[4])));
}
#else
int main(int argc, char ** argv) {
    if (argc < 5) return 2;
    return ejecutar(argv[1], argv[2], argv[3], std::max(1, atoi(argv[4])));
}
#endif
