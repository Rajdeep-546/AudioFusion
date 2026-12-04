package local.audiofusion

import android.app.*
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.*
import android.media.projection.*
import android.os.*
import androidx.compose.runtime.mutableStateOf
import java.io.DataOutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.cert.X509Certificate
import javax.net.ssl.*

class StreamService : Service() {
    companion object { val state = mutableStateOf("Idle") }
    private val main = Handler(Looper.getMainLooper())
    private var projection: MediaProjection? = null
    @Volatile private var running = false
    private val socket = Socket()
    override fun onBind(intent: Intent?) = null
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (running) return START_NOT_STICKY
        val manager = requireNotNull(getSystemService(NotificationManager::class.java))
        manager.createNotificationChannel(NotificationChannel("capture","Playback sharing",NotificationManager.IMPORTANCE_LOW))
        val notification = Notification.Builder(this,"capture").setSmallIcon(android.R.drawable.ic_media_play)
            .setContentTitle("AudioFusion playback sharing").setContentText("Open AudioFusion Companion to stop.").setOngoing(true).build()
        startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        try {
            val grant = requireNotNull(intent?.getParcelableExtra<Intent>("grant"))
            val session = requireNotNull(requireNotNull(getSystemService(MediaProjectionManager::class.java)).getMediaProjection(Activity.RESULT_OK,grant))
            projection = session
            session.registerCallback(object : MediaProjection.Callback() { override fun onStop() { stopSelf() } }, main)
            running = true
            state.value = "Connecting"
            val invite = intent?.getStringExtra("invitation").orEmpty()
            Thread {
                try { transmit(session,invite,intent?.getBooleanExtra("shareBand",false)==true) }
                catch (e: Exception) { if (running) main.post { state.value = "Sharing ended. " + e.message } }
                finally { main.post { stopSelf() } }
            }.start()
        } catch (e: Exception) { state.value = e.message ?: "Unable to start capture"; stopSelf() }
        return START_NOT_STICKY
    }
    private fun transmit(session: MediaProjection, invitation: String, shareBand: Boolean) {
        val parts = invitation.split(',')
        require(parts.size == 4 && parts.drop(2).all { it.matches(Regex("[a-fA-F0-9]{64}")) }) { "Invalid invitation" }
        fun decode(value: String) = value.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
        val pin = decode(parts[2])
        val trust = object : X509TrustManager {
            override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
            override fun checkClientTrusted(chain: Array<X509Certificate>, auth: String) = throw java.security.cert.CertificateException()
            override fun checkServerTrusted(chain: Array<X509Certificate>, auth: String) {
                val cert = chain.first()
                cert.checkValidity()
                if (!MessageDigest.isEqual(pin, MessageDigest.getInstance("SHA-256").digest(cert.encoded)))
                    throw java.security.cert.CertificateException("PC certificate does not match the invitation")
            }
        }
        val ctx = SSLContext.getInstance("TLS").apply { init(null,arrayOf<TrustManager>(trust),null) }
        val port = parts[1].toInt()
        socket.connect(InetSocketAddress(parts[0], port),5000)
        socket.soTimeout = 8000
        (ctx.socketFactory.createSocket(socket,parts[0],port,true) as SSLSocket).use { tls ->
            if (shareBand) tls.sslParameters = tls.sslParameters.apply { applicationProtocols = arrayOf("audiofusion-wlan1") }
            tls.startHandshake()
            val out = DataOutputStream(tls.outputStream)
            out.writeBytes("AF01"); out.write(decode(parts[3])); out.flush()
            require(tls.inputStream.read() == 1) { "PC declined the invitation" }
            if (tls.applicationProtocol == "audiofusion-wlan1") {
                val frequency = runCatching {
                    val cm = requireNotNull(getSystemService(android.net.ConnectivityManager::class.java))
                    val info = cm.getNetworkCapabilities(cm.activeNetwork)?.transportInfo as? android.net.wifi.WifiInfo
                    info?.frequency ?: 0
                }.getOrDefault(0)
                out.writeInt(frequency)
            }
            val config = AudioPlaybackCaptureConfiguration.Builder(session).addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                .addMatchingUsage(AudioAttributes.USAGE_GAME).build()
            val format = AudioFormat.Builder().setSampleRate(48000).setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                .setChannelMask(AudioFormat.CHANNEL_IN_STEREO).build()
            val recorder = AudioRecord.Builder().setAudioFormat(format).setAudioPlaybackCaptureConfig(config)
                .setBufferSizeInBytes(maxOf(7680,AudioRecord.getMinBufferSize(48000,AudioFormat.CHANNEL_IN_STEREO,AudioFormat.ENCODING_PCM_16BIT))).build()
            try {
                recorder.startRecording()
                main.post { if (running) state.value = "Sharing stereo PCM • 48 kHz" }
                val data = ByteArray(1920)
                var sequence = 0
                var audible = false
                while (running) {
                    var offset = 0
                    while (running && offset < data.size) {
                        val count = recorder.read(data,offset,data.size-offset)
                        check(count > 0) { "Audio capture stopped ($count)" }
                        offset += count
                    }
                    if (running) {
                        if (!audible) audible = data.any { it != 0.toByte() }
                        out.writeInt(sequence++); out.write(data)
                        if (sequence % 100 == 0) {
                            val report = if (audible) "Sharing stereo PCM • audio detected" else "Sharing stereo PCM • captured silence. Try a local audio file in a player that allows capture."
                            main.post { if (running) state.value = report }
                            audible = false
                        }
                    }
                }
            } finally { recorder.release() }
        }
    }
    override fun onDestroy() {
        running = false
        socket.close()
        projection?.stop()
        if (state.value == "Connecting" || state.value.startsWith("Sharing stereo")) state.value = "Stopped"
        super.onDestroy()
    }
}



