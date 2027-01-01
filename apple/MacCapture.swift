import ScreenCaptureKit

@available(macOS 13.0, *)
final class MacCapture: NSObject, SCStreamOutput, SCStreamDelegate {
    private var stream:SCStream?
    private let work = DispatchQueue(label:"playbridge.capture")
    private var relay:Relay?
    private var busy = false
    func toggle(_ msg:[String:Any]) throws {
        if busy {throw Fault("正在切换音源")}
        if msg["op"] as? String == "start", relay != nil {throw Fault("已有投送正在进行")}
        busy = true
        if msg["op"] as? String == "stop" {
            Task {await stop()}
            return
        }
        Task {
            do {
                let capture = try Relay(msg["ip"] as? String ?? "",flac:msg["flac"] as? Bool == true,resume:msg["resume"] as? Bool == true)
                let content = try await SCShareableContent.excludingDesktopWindows(false,onScreenWindowsOnly:true)
                guard let display = content.displays.first else {throw Fault("未找到显示器")}
                let config = SCStreamConfiguration()
                config.capturesAudio = true;config.excludesCurrentProcessAudio = true
                config.sampleRate = 48000;config.channelCount = 2
                config.width = 4;config.height = 4
                let filter = SCContentFilter(display:display,excludingWindows:[])
                let s = SCStream(filter:filter,configuration:config,delegate:self)
                try s.addStreamOutput(self,type:.audio,sampleHandlerQueue:work)
                try await s.startCapture()
                stream = s
                capture.interrupted = { [weak self] note in
                    DispatchQueue.main.async {shared.set(note,forKey:"error");self?.abort()}
                }
                work.sync {relay = capture}
                try capture.start()
                await MainActor.run {self.busy = false}
            } catch {
                shared.set(error.localizedDescription,forKey:"error")
                await stop(failed:true)
            }
        }
    }
    var active:Bool {busy || relay != nil}
    var connecting:Bool {busy}
    func stream(_ stream:SCStream,didOutputSampleBuffer sampleBuffer:CMSampleBuffer,of type:SCStreamOutputType){
        if type == .audio {relay?.receive(sampleBuffer)}
    }
    private func abort(){
        guard !busy,relay != nil else {return}
        busy = true;Task {await stop()}
    }
    func stream(_ stream:SCStream,didStopWithError error:Error){
        DispatchQueue.main.async {shared.set(error.localizedDescription,forKey:"error");self.abort()}
    }
    func stop(failed:Bool = false) async {
        if let s = stream {try? await s.stopCapture()}
        stream = nil
        do {try relay?.finish(failed:failed)}catch{shared.set(error.localizedDescription,forKey:"error")}
        work.sync {relay = nil}
        await MainActor.run {self.busy = false}
    }
}

