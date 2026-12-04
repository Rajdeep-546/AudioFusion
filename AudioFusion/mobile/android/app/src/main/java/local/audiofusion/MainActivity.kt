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
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

class MainActivity : ComponentActivity() {
    private var invitation by mutableStateOf("")
    private var message by mutableStateOf("")
    private val capture = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK && result.data != null) {
            startForegroundService(Intent(this, StreamService::class.java)
                .putExtra("grant", result.data).putExtra("invitation", invitation.trim()))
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
                    Column(Modifier.systemBarsPadding().padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        Text("AudioFusion Companion", style = MaterialTheme.typography.headlineSmall)
                        Text("Android asks for screen-sharing permission to copy playback audio. Only audio is sent. If asked, choose Entire screen to include your music app. Phone playback may continue.")
                        OutlinedTextField(invitation, { invitation = it }, label = { Text("PC invitation") })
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
