package local.audiofusion
import android.Manifest
import android.app.Activity
import android.content.Intent
import android.media.projection.MediaProjectionManager
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

class MainActivity : ComponentActivity() {
    private var invitation by mutableStateOf("")
    private var shareBand by mutableStateOf(false)
    private var message by mutableStateOf("")
    private val capture = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK && result.data != null) {
            startForegroundService(Intent(this, StreamService::class.java)
                .putExtra("shareBand", shareBand).putExtra("grant", result.data).putExtra("invitation", invitation.trim()))
        } else message = "Playback capture consent was declined."
    }
    private val permission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) {
            val manager = requireNotNull(getSystemService(MediaProjectionManager::class.java))
            val request = if (android.os.Build.VERSION.SDK_INT >= 34) manager.createScreenCaptureIntent(android.media.projection.MediaProjectionConfig.createConfigForDefaultDisplay()) else manager.createScreenCaptureIntent()
            capture.launch(request)
        }
        else message = "Audio permission is required to capture eligible playback."
    }
    private val scan = registerForActivityResult(com.journeyapps.barcodescanner.ScanContract()) { result ->
        val code = result.contents?.trim()
        if (code == null) {
            message = "Scan cancelled. You can scan again or paste the invitation."
        } else {
            val parts = code.split(',')
            val ip = parts.first().split('.').map { it.toIntOrNull() ?: -1 }
            val valid = parts.size == 4 && ip.size == 4 && ip.all { it in 0..255 } &&
                (ip[0] == 10 || (ip[0] == 192 && ip[1] == 168) || (ip[0] == 172 && ip[1] in 16..31)) &&
                (parts[1].toIntOrNull() ?: 0) in 1..65535 &&
                parts.drop(2).all { it.matches(Regex("[A-Fa-f0-9]{64}")) }
            if (valid) {
                invitation = code
                message = ""
                permission.launch(Manifest.permission.RECORD_AUDIO)
            } else message = "Scan the invitation shown in AudioFusion’s Wi-Fi tab."
        }
    }
    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString("invitation", invitation)
    }
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        invitation = savedInstanceState?.getString("invitation").orEmpty()
        setContent {
            MaterialTheme(colorScheme = if (isSystemInDarkTheme()) darkColorScheme() else lightColorScheme()) {
                Surface(Modifier.fillMaxSize()) {
                    Column(Modifier.systemBarsPadding().verticalScroll(rememberScrollState()).padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        Text("AudioFusion Companion", style = MaterialTheme.typography.headlineSmall)
                        Text("Android asks for screen-sharing permission to copy playback audio. Only audio is sent. If asked, choose Entire screen to include your music app. Phone playback may continue.")
                        Button(onClick = {
                            scan.launch(com.journeyapps.barcodescanner.ScanOptions()
                                .setDesiredBarcodeFormats(com.journeyapps.barcodescanner.ScanOptions.QR_CODE)
                                .setPrompt("Point the camera at the AudioFusion PC invitation")
                                .setBeepEnabled(false))
                        }) { Text("Scan QR and connect") }
                        OutlinedTextField(invitation, { invitation = it }, label = { Text("PC invitation") })
                        Row { Checkbox(shareBand, { shareBand = it }); Text("Include phone Wi-Fi frequency in PC diagnostics") }
                        TextButton(onClick = {
                            val clipboard = getSystemService(android.content.ClipboardManager::class.java)
                            val text = clipboard?.primaryClip?.takeIf { it.itemCount > 0 }
                                ?.getItemAt(0)?.text?.toString()?.trim()
                            if (text.isNullOrEmpty()) message = "Copy the code from the laptop QR first."
                            else { invitation = text; message = "" }
                        }) { Text("Paste invitation") }
                        Button(onClick = { message = ""; permission.launch(Manifest.permission.RECORD_AUDIO) }, enabled = invitation.isNotBlank()) { Text("Share playback") }
                        OutlinedButton(onClick = { stopService(Intent(this@MainActivity, StreamService::class.java)) }) { Text("Stop sharing") }
                        Text(message.ifBlank { StreamService.state.value })
                    }
                }
            }
        }
    }
}


