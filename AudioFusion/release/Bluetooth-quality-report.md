# Bluetooth quality and compatibility

## Reproducing a quality change
Open Diagnostics, start the trace, then start headphone playback so Windows has the opportunity to emit a negotiation event. Mark the quality change while you hear it. Stop the trace to decode the ETL and export the text report. Trace collection is off on launch. Each ETL is bounded to 16 MB and stored under LocalAppData/AudioFusion/Traces. Remove old captures when no longer needed.

## Evidence and interpretation
The Microsoft BthA2dp A2dpStreaming event can expose the outgoing standard codec ID. The decoder checks the provider, event name and named field. A result applies to the observed Windows stack event; the capture does not attribute it to an individual headphone when several outputs are present. The last observation is historical. A PCM mix rate and a mono endpoint alone cannot establish a Bluetooth codec or HFP transition. MediaTek Bluetooth Adapter 1.3.17.167 was enumerated on the build PC. Codec negotiation on that adapter and on other adapters remains unverified. Third-party USB audio transmitters, LE Audio, incoming phone codec details and headphone capability lists have no verified decoder here. Manual codec selection is disabled.

## Stability
The previous Wi-Fi overflow branch cleared up to 300 ms of queued sound. The updated branch drops one 10 ms block when more space is needed. An empty playing buffer triggers rebuffering with a progressively larger target up to 240 ms. This trades added delay for recovery. Occupancy-based recovery does not implement continuous clock-drift resampling. Windows manages its own Bluetooth queues. The application does not open a microphone, loop back Windows audio, or modify registry and driver settings. In voice applications choose the laptop microphone, then compare headphone output with that voice app closed.

## Verification
Passed on the build host: release publish and installer creation, five native tabs, TLS authentication and receipt of 20 silent PCM frames. These are functional checks. No acoustic, codec negotiation, RF interference, HFP switch, trace overhead, clipping or eight-hour stability result is available. To isolate the hardware path, play the same track directly from the phone to the headphones, from Windows alone, over the incoming Bluetooth bridge, with both playing, and from the Wi-Fi companion. Record the endpoint, microphone use and time of each change. Compare repeated runs with tracing on and off before attributing differences to tracing.
