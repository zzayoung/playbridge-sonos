import Foundation
import Network
import AVFoundation

private final class Reader {
    let connection:NWConnection
    var number = 0, pending = 0
    init(_ connection:NWConnection){ self.connection = connection }
}

final class Relay {
    let room:Room
    let wire:Wire
    let resume:Bool
    let path:String
    private let queue = DispatchQueue(label:"playbridge.audio")
    private var listener:NWListener?
    private var clients = [Reader]()
    private var old = "", meta = "", uri = ""
    private var position = [String:String]()
    private var paused = false
    private let output = AVAudioFormat(standardFormatWithSampleRate:48000,channels:2)!
    private var converter: AVAudioConverter?
    private var samples = [Float]()
    private var bytes = 0, measured = Date()
    private var began = Date()
    private var lastSent = Date.distantPast
    private var timer:DispatchSourceTimer?
    var interrupted:((String)->Void)?
    init(_ ip:String, flac:Bool, resume:Bool) throws {
        room = try Room(ip); wire = Wire(flac:flac); self.resume = resume
        path = "/playbridge/"+UUID().uuidString+(flac ? ".flac" : ".wav")
    }

    func start() throws {
        let local = try room.localIP()
        let params = NWParameters.tcp
        params.requiredLocalEndpoint = .hostPort(host:NWEndpoint.Host(local),port:.any)
        let server = try NWListener(using:params)
        listener = server
        let ready = DispatchSemaphore(value:0)
        server.stateUpdateHandler = { state in
            switch state { case .ready,.failed(_): ready.signal(); default:break }
        }
        server.newConnectionHandler = { [weak self] c in self?.accept(c) }
        server.start(queue:queue)
        guard ready.wait(timeout:.now()+4) == .success,let port = server.port else { throw Fault("无法启动本地音频服务") }
        uri = "http://\(local):\(port.rawValue)\(path)"
        let m = try room.av("GetMediaInfo")
        old = m["CurrentURI"] ?? ""; meta = m["CurrentURIMetaData"] ?? ""
        guard !old.hasPrefix("x-rincon:") else { throw Fault("请选择分组主音箱") }
        let state = try room.av("GetTransportInfo")["CurrentTransportState"]
        guard state != "TRANSITIONING" else {throw Fault("请等待音箱切歌完成")}
        if state == "PLAYING" {
            let actions = try room.av("GetCurrentTransportActions")["Actions"] ?? ""
            try room.av(actions.contains("Pause") ? "Pause" : "Stop")
            paused = true
            var settled = false
            for _ in 0..<12 {
                let now = try room.av("GetTransportInfo")["CurrentTransportState"] ?? ""
                if ["PAUSED_PLAYBACK","STOPPED"].contains(now) {settled = true;break}
                Thread.sleep(forTimeInterval:0.1)
            }
            if !settled {throw Fault("音箱没有确认暂停")}
        }
        position = try room.av("GetPositionInfo")
        guard try room.av("GetMediaInfo")["CurrentURI"] == old else {throw Fault("音源已更换")}
        try room.set(uri)
        try room.av("Play",[("Speed","1")])
        queue.sync {
            began = Date()
            let timer = DispatchSource.makeTimerSource(queue:queue)
            self.timer = timer
            timer.schedule(deadline:.now()+1,repeating:1)
            timer.setEventHandler { [weak self] in
                guard let s = self else {return}
                let now = Date()
                let mbps = Double(s.bytes)*0.000008 / now.timeIntervalSince(s.measured)
                shared.set(String(format:"%.2f",mbps),forKey:"rate")
                shared.set(now.timeIntervalSince1970,forKey:"heartbeat")
                s.bytes = 0; s.measured = now
                if now.timeIntervalSince(max(s.began,s.lastSent)) > 10 {
                    s.timer?.cancel();s.interrupted?("未持续收到音频，投送已停止")
                }
            }
            timer.resume()
        }
    }

    private func accept(_ c:NWConnection) {
        guard case .hostPort(let host,_) = c.endpoint, case .ipv4(let ip) = host,
              ip.rawValue == IPv4Address(room.ip)?.rawValue else { c.cancel();return }
        c.start(queue:queue)
        c.stateUpdateHandler = { [weak self,weak c] state in
            switch state {
            case .failed(_),.cancelled:self?.clients.removeAll { $0.connection === c }
            default:break
            }
        }
        readRequest(c,Data())
    }
    private func readRequest(_ c:NWConnection,_ part:Data) {
        c.receive(minimumIncompleteLength:1,maximumLength:4096){[weak self] data,_,end,error in
            guard let s = self,let data = data,error == nil else {c.cancel();return}
            let buf = part+data
            let line = String(decoding:buf,as:UTF8.self)
            if !line.contains("\r\n\r\n") && buf.count < 8192 && !end {s.readRequest(c,buf);return}
            let head = line.hasPrefix("HEAD \(s.path) ")
            guard head || line.hasPrefix("GET \(s.path) ") else {c.cancel();return}
            let mime = s.wire.flac ? "audio/flac" : "audio/wav"
            var response = Data("HTTP/1.1 200 OK\r\nContent-Type: \(mime)\r\nCache-Control: no-store\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n".utf8)
            if !head {
                response.append(s.wire.header)
                if !s.wire.flac {response.append(Data(count:38400))}
            }
            c.send(content:response,completion:.contentProcessed { err in if head || err != nil {c.cancel()} })
            if !head {s.clients.append(Reader(c))}
        }
    }
    func receive(_ sample:CMSampleBuffer) {
        guard CMSampleBufferDataIsReady(sample),let format = CMSampleBufferGetFormatDescription(sample) else {return}
        let inputFormat = AVAudioFormat(cmAudioFormatDescription:format)
        let count = CMSampleBufferGetNumSamples(sample)
        guard count>0,let pcm = AVAudioPCMBuffer(pcmFormat:inputFormat,frameCapacity:AVAudioFrameCount(count)) else {return}
        pcm.frameLength = pcm.frameCapacity
        guard CMSampleBufferCopyPCMDataIntoAudioBufferList(sample,at:0,frameCount:Int32(count),into:pcm.mutableAudioBufferList) == noErr else {return}
        queue.async {self.convert(pcm)}
    }
    private func convert(_ pcm:AVAudioPCMBuffer) {
        if clients.isEmpty {return}
        if converter?.inputFormat != pcm.format { converter = AVAudioConverter(from:pcm.format,to:output) }
        let capacity = AVAudioFrameCount(Double(pcm.frameLength)*48000/pcm.format.sampleRate)+64
        guard let converter = converter,let out = AVAudioPCMBuffer(pcmFormat:output,frameCapacity:capacity) else {return}
        var supplied = false
        let status = converter.convert(to:out,error:nil){_,flag in
            if supplied {flag.pointee = .noDataNow;return nil}
            supplied = true;flag.pointee = .haveData;return pcm
        }
        guard status != .error,let channels = out.floatChannelData else {return}
        for i in 0..<Int(out.frameLength) {
            samples.append(channels[0][i]);samples.append(channels[1][i])
            if samples.count<960 {continue}
            for client in clients {
                if client.pending>30 {client.connection.cancel();continue}
                let data = wire.frame(samples,number:client.number)
                client.number += 1;client.pending += 1
                client.connection.send(content:data,completion:.contentProcessed { [weak self] error in
                    client.pending -= 1
                    if error != nil {client.connection.cancel();return}
                    self?.bytes += data.count;self?.lastSent = Date()
                })
            }
            samples.removeAll(keepingCapacity:true)
        }
    }

    func finish(failed:Bool = false) throws {
        defer {
            queue.sync {
                timer?.cancel();listener?.cancel()
                for reader in clients {reader.connection.cancel()}
                clients.removeAll()
                shared.removeObject(forKey:"heartbeat");shared.removeObject(forKey:"rate")
            }
        }
        if uri.isEmpty {return}
        let current = try room.av("GetMediaInfo")["CurrentURI"]
        if current == uri {
            _ = try? room.av("Stop")
            if old.isEmpty || old.contains("/playbridge/") {return}
            try room.set(old,meta)
            if old.hasPrefix("x-rincon-queue:"),let n = position["Track"],n != "0" {
                try room.av("Seek",[("Unit","TRACK_NR"),("Target",n)])
            }
            if let t = position["RelTime"],t.contains(":") {_ = try? room.av("Seek",[("Unit","REL_TIME"),("Target",t)])}
        } else if current != old || !failed {return}
        if paused && (resume || failed) {try room.av("Play",[("Speed","1")])}
    }
}

