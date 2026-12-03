// btbridge: classic Bluetooth helper for the PM-241-BT label printer.
//   btbridge scan            -> lines "ADDR|NAME|PAIRED(0/1)"
//   btbridge pair <ADDR>     -> pair (PIN 0000 if requested)
//   btbridge send <ADDR>     -> read stdin, write to the printer's RFCOMM serial channel
import Foundation
import IOBluetooth

func fail(_ msg: String) -> Never {
    FileHandle.standardError.write((msg + "\n").data(using: .utf8)!)
    exit(1)
}

func spin(_ seconds: Double, until done: () -> Bool = { false }) {
    let end = Date().addingTimeInterval(seconds)
    while Date() < end && !done() {
        RunLoop.main.run(mode: .default, before: Date().addingTimeInterval(0.1))
    }
}

func device(_ addr: String) -> IOBluetoothDevice {
    guard let d = IOBluetoothDevice(addressString: addr) else { fail("Invalid Bluetooth address: \(addr)") }
    return d
}

// MARK: rfcomm
final class ChanDelegate: NSObject, IOBluetoothRFCOMMChannelDelegate {
    var opened = false
    var status: IOReturn = 0
    var done = false
    func rfcommChannelOpenComplete(_ ch: IOBluetoothRFCOMMChannel!, status error: IOReturn) {
        status = error; opened = (error == kIOReturnSuccess); done = true
    }
    func rfcommChannelClosed(_ ch: IOBluetoothRFCOMMChannel!) { done = true }
}

// MARK: scan
final class Scanner: NSObject, IOBluetoothDeviceInquiryDelegate {
    var found: [String: (String, Bool)] = [:]
    var finished = false
    func deviceInquiryDeviceFound(_ sender: IOBluetoothDeviceInquiry!, device: IOBluetoothDevice!) {
        found[device.addressString ?? "?"] = (device.name ?? "?", device.isPaired())
    }
    func deviceInquiryComplete(_ sender: IOBluetoothDeviceInquiry!, error: IOReturn, aborted: Bool) { finished = true }
}

// MARK: pair
final class Pairer: NSObject, IOBluetoothDevicePairDelegate {
    var done = false
    var error: IOReturn = 0
    func devicePairingPINCodeRequest(_ sender: Any!) {
        var pin = BluetoothPINCode()
        pin.data = (0x30, 0x30, 0x30, 0x30, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) // "0000"
        (sender as? IOBluetoothDevicePair)?.replyPINCode(4, pinCode: &pin)
    }
    func devicePairingUserConfirmationRequest(_ sender: Any!, numericValue: BluetoothNumericValue) {
        (sender as? IOBluetoothDevicePair)?.replyUserConfirmation(true)
    }
    func devicePairingFinished(_ sender: Any!, error: IOReturn) { self.error = error; done = true }
}

let args = CommandLine.arguments
guard args.count >= 2 else { fail("usage: btbridge scan | pair <addr> | send <addr>") }

switch args[1] {
case "scan":
    let s = Scanner()
    guard let inq = IOBluetoothDeviceInquiry(delegate: s) else { fail("Cannot start inquiry") }
    inq.inquiryLength = 8
    inq.updateNewDeviceNames = true
    if inq.start() != kIOReturnSuccess { fail("Bluetooth inquiry failed (is Bluetooth on / permission granted?)") }
    spin(20) { s.finished }
    for (addr, v) in s.found { print("\(addr)|\(v.0)|\(v.1 ? 1 : 0)") }

case "pair":
    guard args.count >= 3 else { fail("pair needs an address") }
    let d = device(args[2])
    if d.isPaired() { break }
    let p = Pairer()
    guard let pair = IOBluetoothDevicePair(device: d) else { fail("Cannot create pairing session") }
    pair.delegate = p
    if pair.start() != kIOReturnSuccess { fail("Pairing could not start") }
    spin(30) { p.done }
    if !p.done { fail("Pairing timed out") }
    if p.error != kIOReturnSuccess { fail("Pairing failed (IOReturn 0x\(String(UInt32(bitPattern: p.error), radix: 16)))") }

case "check":
    // exit 0 = paired and reachable right now; 2 = not paired; 3 = unreachable
    guard args.count >= 3 else { fail("check needs an address") }
    let d = device(args[2])
    if !d.isPaired() { exit(2) }
    if d.isConnected() { exit(0) }
    let r = d.openConnection()
    if r != kIOReturnSuccess { exit(3) }
    _ = d.closeConnection()

case "sdp":
    guard args.count >= 3 else { fail("sdp needs an address") }
    let d = device(args[2])
    print("paired=\(d.isPaired()) connected=\(d.isConnected())")
    if !d.isConnected() { print("openConnection -> 0x\(String(UInt32(bitPattern: d.openConnection()), radix: 16))") }
    _ = d.performSDPQuery(nil)
    spin(8)
    for case let rec as IOBluetoothSDPServiceRecord in (d.services ?? []) {
        var id: BluetoothRFCOMMChannelID = 0
        let ok = rec.getRFCOMMChannelID(&id) == kIOReturnSuccess
        let serial = rec.hasService(from: [IOBluetoothSDPUUID(uuid16: 0x1101)!])
        print("service '\(rec.getServiceName() ?? "?")' rfcomm=\(ok ? String(id) : "-") serialPortUUID=\(serial)")
    }

case "send":
    guard args.count >= 3 else { fail("send needs an address") }
    let d = device(args[2])
    let payload = FileHandle.standardInput.readDataToEndOfFile()
    if payload.isEmpty { fail("No data on stdin") }

    if !d.isConnected() {
        let r = d.openConnection()
        if r != kIOReturnSuccess { fail("Cannot connect (IOReturn 0x\(String(UInt32(bitPattern: r), radix: 16))). Is the printer on and in range?") }
    }
    // SDP: find the serial port service.
    _ = d.performSDPQuery(nil)
    func channels() -> [BluetoothRFCOMMChannelID] {
        var ids: [BluetoothRFCOMMChannelID] = []
        for case let rec as IOBluetoothSDPServiceRecord in (d.services ?? []) {
            var id: BluetoothRFCOMMChannelID = 0
            if rec.getRFCOMMChannelID(&id) == kIOReturnSuccess, !ids.contains(id) { ids.append(id) }
        }
        return ids.sorted()
    }
    spin(10) { !channels().isEmpty }
    let candidates = channels()
    if candidates.isEmpty { fail("No RFCOMM serial service found on the printer") }

    var channel: IOBluetoothRFCOMMChannel?
    var errors: [String] = []
    var delegates: [ChanDelegate] = []
    for id in candidates {
        var ch: IOBluetoothRFCOMMChannel?
        let cd = ChanDelegate()
        delegates.append(cd)
        let r = d.openRFCOMMChannelAsync(&ch, withChannelID: id, delegate: cd)
        if r == kIOReturnSuccess {
            spin(10) { cd.done }
            if cd.opened, ch != nil { channel = ch; break }
            errors.append("ch \(id): open complete 0x\(String(UInt32(bitPattern: cd.status), radix: 16))")
        } else {
            errors.append("ch \(id): 0x\(String(UInt32(bitPattern: r), radix: 16))")
        }
    }
    guard let ch = channel else { fail("Cannot open any RFCOMM channel (\(errors.joined(separator: ", ")))") }
    let mtu = max(20, Int(ch.getMTU()))
    var bytes = [UInt8](payload)
    var offset = 0
    while offset < bytes.count {
        let n = min(mtu, bytes.count - offset)
        let wr = bytes.withUnsafeMutableBytes { raw in
            ch.writeSync(raw.baseAddress! + offset, length: UInt16(n))
        }
        if wr != kIOReturnSuccess { fail("RFCOMM write failed (IOReturn 0x\(String(UInt32(bitPattern: wr), radix: 16)))") }
        offset += n
    }
    spin(1.0) // let the printer drain before closing
    _ = ch.close()
    _ = d.closeConnection()

default:
    fail("unknown command \(args[1])")
}
