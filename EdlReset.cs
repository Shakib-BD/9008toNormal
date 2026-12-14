using System;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace EdlToNormal
{
    /// <summary>
    /// Loader-free reset. Talks to the 9008 port directly, so no chip-specific
    /// firehose loader is needed.
    ///
    /// Sahara (fresh 9008):
    ///   device HELLO(0x01) -> host HELLO_RESP(0x02, mode = COMMAND 3)
    ///   device CMD_READY(0x0B) -> host RESET(0x07) -> device RESET_RSP(0x08), reboots.
    /// If the device refuses command mode it answers END_TRANSFER(0x04); RESET is
    /// accepted in that state too. If it ignores the mode and asks for a loader
    /// (READ_DATA), any packet we send is taken as image bytes, so we feed it a
    /// dummy block to make it abort with END_TRANSFER, then send RESET.
    ///
    /// Firehose (a loader is already running): &lt;power value="reset"/&gt;.
    /// </summary>
    internal static class EdlReset
    {
        private const uint Hello = 0x01, HelloResp = 0x02, ReadData = 0x03, EndTransfer = 0x04,
                           Reset = 0x07, ResetResp = 0x08, CmdReady = 0x0B, ReadData64 = 0x12;
        private const uint ModeImageTx = 0, ModeCommand = 3;

        public static RebootResult Run(string port, Action<string> log)
        {
            SerialPort sp = null;
            try
            {
                sp = new SerialPort(port, 115200) { ReadTimeout = 300, WriteTimeout = 2000 };
                sp.Open();
            }
            catch (Exception ex)
            {
                sp?.Dispose();
                return Fail("Could not open " + port + ": " + ex.Message + " (close other EDL tools)", false);
            }

            return Run(new SerialLink(sp), log, () => { try { sp.Close(); } catch { } sp.Dispose(); });
        }

        internal static RebootResult Run(Link link, Action<string> log, Action dispose = null)
        {
            try
            {
                var first = link.ReadAny(2500);

                if (IsXml(first))
                {
                    log("Firehose is running, sending power reset…");
                    return FirehoseReset(link, log);
                }

                byte[] hello;
                if (first.Length >= 16 && U32(first, 0) == Hello)
                {
                    hello = first;
                    log("Sahara hello: version " + U32(first, 8) + ", min " + U32(first, 12) + ", mode " + (first.Length >= 24 ? U32(first, 20) : 0) + ".");
                }
                else if (first.Length >= 8)
                {
                    log("Device sent Sahara packet 0x" + U32(first, 0).ToString("X") + " instead of hello.");
                    return AfterHelloResp(link, first, log);
                }
                else
                {
                    // Hello was sent before we opened the port: answer it anyway.
                    log("No hello (already sent before the port opened). Answering blindly…");
                    hello = new byte[16];
                    Put(hello, 0, Hello); Put(hello, 4, 0x30); Put(hello, 8, 2); Put(hello, 12, 1);
                }

                var reply = SendHelloResp(link, hello, ModeCommand);
                if (reply.Length == 0)
                {
                    // Some PBLs drop the first response when it arrives early; one retry.
                    Thread.Sleep(300);
                    reply = SendHelloResp(link, hello, ModeCommand);
                }
                if (IsXml(reply))
                {
                    log("Firehose is running, sending power reset…");
                    return FirehoseReset(link, log);
                }
                if (reply.Length == 0)
                    return Fail("Device did not answer the Sahara handshake", true);

                return AfterHelloResp(link, reply, log);
            }
            catch (Exception ex)
            {
                return Fail("Port error: " + ex.Message, true);
            }
            finally
            {
                dispose?.Invoke();
            }
        }

        private static RebootResult AfterHelloResp(Link link, byte[] pkt, Action<string> log)
        {
            uint cmd = U32(pkt, 0);

            if (cmd == CmdReady)
            {
                log("Command mode ready, sending reset…");
                return SaharaReset(link, log);
            }

            if (cmd == EndTransfer)
            {
                log("Device ended the session (status 0x" + (pkt.Length >= 16 ? U32(pkt, 12) : 0).ToString("X") + "), sending reset…");
                return SaharaReset(link, log);
            }

            if (cmd == ReadData || cmd == ReadData64)
            {
                // Device is waiting for loader bytes; a RESET packet now would be eaten as data.
                uint len = cmd == ReadData64 ? (pkt.Length >= 32 ? (uint)BitConverter.ToUInt64(pkt, 24) : 0x50u)
                                             : (pkt.Length >= 20 ? U32(pkt, 16) : 0x50u);
                if (len == 0 || len > 0x10000) len = 0x50;
                log("Device wants a loader (" + len + " bytes). Sending dummy data to cancel…");
                link.Write(new byte[len], 0, (int)len);

                var r = link.ReadAny(3000);
                if (r.Length >= 8 && U32(r, 0) == EndTransfer)
                {
                    log("Loader cancelled (status 0x" + (r.Length >= 16 ? U32(r, 12) : 0).ToString("X") + "), sending reset…");
                    return SaharaReset(link, log);
                }
                if (r.Length >= 8 && (U32(r, 0) == ReadData || U32(r, 0) == ReadData64))
                    return Fail("Device keeps asking for a signed loader", true);
                return SaharaReset(link, log);
            }

            if (cmd == Hello)
            {
                // Device restarted the handshake: answer it properly.
                var r = SendHelloResp(link, pkt, ModeCommand);
                if (r.Length >= 8 && U32(r, 0) != Hello) return AfterHelloResp(link, r, log);
            }

            log("Unexpected Sahara packet 0x" + cmd.ToString("X") + ", sending reset…");
            return SaharaReset(link, log);
        }

        private static byte[] SendHelloResp(Link link, byte[] hello, uint mode)
        {
            // HELLO_RESP (48 bytes): cmd, len, version, version_min, status, mode, 6 reserved.
            uint version = U32(hello, 8);
            uint min = hello.Length >= 16 ? U32(hello, 12) : 1;
            var resp = new byte[0x30];
            Put(resp, 0, HelloResp);
            Put(resp, 4, 0x30);
            Put(resp, 8, version);
            Put(resp, 12, min);
            Put(resp, 16, 0);
            Put(resp, 20, mode);
            for (uint i = 0; i < 6; i++) Put(resp, 24 + (int)i * 4, i + 1);
            link.Write(resp, 0, resp.Length);
            return link.ReadAny(2000);
        }

        private static RebootResult SaharaReset(Link link, Action<string> log)
        {
            var pkt = new byte[8];
            Put(pkt, 0, Reset);
            Put(pkt, 4, 8);
            link.Write(pkt, 0, pkt.Length);

            var r = link.ReadAny(3000);
            if (r.Length >= 8 && U32(r, 0) == ResetResp)
                return Ok("Sahara reset accepted");
            if (link.WaitGone(8000))
                return Ok("Device left 9008 mode");
            if (r.Length >= 8 && U32(r, 0) == EndTransfer)
                return Fail("Reset refused (status 0x" + (r.Length >= 16 ? U32(r, 12) : 0).ToString("X") + ")", true);
            return Fail("Device did not respond to Sahara reset", true);
        }

        private static RebootResult FirehoseReset(Link link, Action<string> log)
        {
            var bytes = Encoding.ASCII.GetBytes("<?xml version=\"1.0\" ?><data><power value=\"reset\" /></data>");
            link.Write(bytes, 0, bytes.Length);

            var deadline = DateTime.UtcNow.AddSeconds(3);
            var sb = new StringBuilder();
            while (DateTime.UtcNow < deadline)
            {
                var r = link.ReadAny(500);
                if (r.Length == 0) continue;
                sb.Append(Encoding.ASCII.GetString(r));
                if (sb.ToString().Contains("value=\"ACK\"")) return Ok("Firehose reset accepted");
                if (sb.ToString().Contains("value=\"NAK\"")) break;
            }
            if (link.WaitGone(4000)) return Ok("Device left 9008 mode");
            return Fail("No Firehose response", true);
        }

        // ------------------------------------------------------------ helpers

        /// <summary>Byte pipe to the device (a COM port in the app, a fake in tests).</summary>
        internal abstract class Link
        {
            public abstract void Write(byte[] b, int off, int len);
            public abstract byte[] ReadAny(int ms);
            public abstract bool WaitGone(int ms);
        }

        private sealed class SerialLink : Link
        {
            private readonly SerialPort _sp;
            public SerialLink(SerialPort sp) { _sp = sp; }
            public override void Write(byte[] b, int off, int len) => _sp.Write(b, off, len);

            public override byte[] ReadAny(int ms)
            {
                var buf = new byte[4096];
                var acc = new MemoryStream();
                var end = DateTime.UtcNow.AddMilliseconds(ms);
                while (DateTime.UtcNow < end)
                {
                    try
                    {
                        int n = _sp.Read(buf, 0, buf.Length);
                        if (n > 0)
                        {
                            acc.Write(buf, 0, n);
                            Thread.Sleep(50);
                            if (_sp.BytesToRead == 0) break;
                        }
                    }
                    catch (TimeoutException) { }
                    catch (IOException) { break; }               // device vanished (rebooting)
                    catch (InvalidOperationException) { break; }
                }
                return acc.ToArray();
            }

            public override bool WaitGone(int ms)
            {
                var end = DateTime.UtcNow.AddMilliseconds(ms);
                while (DateTime.UtcNow < end)
                {
                    if (Array.IndexOf(SerialPort.GetPortNames(), _sp.PortName) < 0) return true;
                    Thread.Sleep(250);
                }
                return false;
            }
        }

        private static bool IsXml(byte[] b) => b.Length > 0 && Encoding.ASCII.GetString(b).IndexOf("<?xml", StringComparison.Ordinal) >= 0;
        private static uint U32(byte[] b, int off) => b.Length >= off + 4 ? BitConverter.ToUInt32(b, off) : 0;
        private static void Put(byte[] b, int off, uint v) => Array.Copy(BitConverter.GetBytes(v), 0, b, off, 4);
        private static RebootResult Ok(string m) => new RebootResult { Success = true, Message = m, Output = "" };
        private static RebootResult Fail(string m, bool saharaUsed) =>
            new RebootResult { Success = false, Message = m, Output = "", SessionUsed = saharaUsed };
    }
}
