import ReplayKit

final class SampleHandler: RPBroadcastSampleHandler {
    private var relay: Relay?
    private var paused = false
    override func broadcastStarted(withSetupInfo setupInfo:[String:NSObject]?) {
        do {
            guard let ip = shared.string(forKey:"ip"),
                  Date().timeIntervalSince1970 - shared.double(forKey:"armed") < 180 else {
                throw Fault("请先在 PlayBridge 中选择音箱并开始投送")
            }
            shared.removeObject(forKey:"armed")
            let stream = try Relay(ip,flac:shared.bool(forKey:"flac"),resume:shared.bool(forKey:"resume"))
            relay = stream
            stream.interrupted = { [weak self] note in self?.end(note) }
            try stream.start()
        }catch{
            try? relay?.finish(failed:true);relay = nil
            end(error.localizedDescription)
        }
    }
    private func end(_ note:String) {
        shared.set(note,forKey:"error")
        DispatchQueue.global().async {
            try? self.relay?.finish()
            self.relay = nil
            self.finishBroadcastWithError(Fault(note))
        }
    }
    override func broadcastPaused(){paused = true}
    override func broadcastResumed(){paused = false}
    override func broadcastFinished(){
        do {try relay?.finish()} catch {shared.set(error.localizedDescription,forKey:"error")}
        relay = nil
    }
    override func processSampleBuffer(_ sampleBuffer:CMSampleBuffer,with sampleBufferType:RPSampleBufferType) {
        if !paused && sampleBufferType == .audioApp {relay?.receive(sampleBuffer)}
    }
}


