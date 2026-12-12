package com.kiwiremote.app

import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.PixelFormat
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.ImageReader
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Handler
import android.os.HandlerThread

/**
 * Vídeo fluido (opção 3): grava a tela com a permissão do Android ("começar a gravar ou transmitir"),
 * em vez dos prints da acessibilidade, que o Android limita a uns 3 por segundo.
 * Só liga quando o usuário toca em "Permitir vídeo fluido" e aceita; o sistema mostra o aviso de gravação
 * enquanto estiver ligado. Para junto com o PARAR TUDO.
 */
object Projection {
    @Volatile var active = false
        private set
    private var mp: MediaProjection? = null
    private var vd: VirtualDisplay? = null
    private var reader: ImageReader? = null
    private var thread: HandlerThread? = null
    @Volatile private var last: Bitmap? = null

    fun start(c: Context, code: Int, data: Intent, w: Int, h: Int, dpi: Int) {
        stop()
        val mpm = c.getSystemService(MediaProjectionManager::class.java)
        val p = mpm.getMediaProjection(code, data) ?: return
        val t = HandlerThread("kiwiremote-projection").also { it.start() }
        val handler = Handler(t.looper)
        p.registerCallback(object : MediaProjection.Callback() {
            override fun onStop() {
                stop()
                RemoteService.self?.projectionEnded()
            }
        }, handler)
        val r = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 2)
        r.setOnImageAvailableListener({ rd ->
            val img = try { rd.acquireLatestImage() } catch (e: Exception) { null } ?: return@setOnImageAvailableListener
            try {
                val plane = img.planes[0]
                val ps = plane.pixelStride; val rs = plane.rowStride
                val bw = rs / ps
                val tmp = Bitmap.createBitmap(bw, img.height, Bitmap.Config.ARGB_8888)
                tmp.copyPixelsFromBuffer(plane.buffer)
                // Cada quadro novo é um bitmap novo; os antigos o coletor de lixo leva (quem estiver usando não quebra).
                last = if (bw != img.width) Bitmap.createBitmap(tmp, 0, 0, img.width, img.height).also { tmp.recycle() } else tmp
            } catch (_: Exception) {
            } finally {
                img.close()
            }
        }, handler)
        val d = p.createVirtualDisplay("KiwiRemote", w, h, dpi, DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, r.surface, null, handler)
        mp = p; vd = d; reader = r; thread = t
        active = true
    }

    /** O quadro mais novo (não recicle: pode estar em uso). */
    fun latest(): Bitmap? = if (active) last else null

    fun stop() {
        active = false
        try { vd?.release() } catch (_: Exception) {}
        try { reader?.close() } catch (_: Exception) {}
        val p = mp
        mp = null; vd = null; reader = null; last = null
        try { p?.stop() } catch (_: Exception) {}
        thread?.quitSafely(); thread = null
    }
}
