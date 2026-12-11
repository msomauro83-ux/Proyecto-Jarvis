using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Jarvis
{
    // Access OneCore through desktop SAPI on a dedicated STA. The recognizer
    // and its message pump do not depend on the main window's visibility.
    // No language tokens or other Windows settings are modified.
    internal sealed class WindowsSpeech : IDisposable
    {
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        private readonly object gate = new object();
        private Thread worker;
        private Exception startupFailure;
        private long capturedBytes;
        private volatile bool listening, disposed, stopping;
        public event Action<string> Heard;
        public event Action<string> Diagnostic;
        public event Action<string> Error;
        internal event Action InputEnded;
        public bool IsListening { get { return listening; } }
        internal long CapturedBytes { get { return Interlocked.Read(ref capturedBytes); } }

        internal static bool HasMexicanRecognizer()
        {
            object token = null;
            try { token = MexicanToken(); return token != null; }
            catch (COMException) { return false; }
            catch (TargetInvocationException) { return false; }
            finally { Release(token); }
        }
        private static object MexicanToken()
        {
            object category = null, tokens = null;
            try
            {
                category = Create("SAPI.SpObjectTokenCategory");
                Call(category, "SetId", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Recognizers", false);
                tokens = Call(category, "EnumerateTokens", "Language=80a", "");
                return Convert.ToInt32(Get(tokens, "Count"), CultureInfo.InvariantCulture) > 0 ? Call(tokens, "Item", 0) : null;
            }
            finally { Release(tokens); Release(category); }
        }
        public void Start() { Start(null); }
        // WAV input tests the production backend without a microphone,
        // sound playback or execution of recognized commands.
        internal void Start(string inputWaveFile)
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("WindowsSpeech");
                if (worker != null) throw new InvalidOperationException("La escucha ya se inició.");
                worker = new Thread(delegate() { Run(inputWaveFile); });
                worker.Name = "Vale.Speech.es-MX";
                worker.IsBackground = true;
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }
            if (!ready.Wait(TimeSpan.FromSeconds(30)))
            {
                Dispose();
                throw new TimeoutException("Windows tardó demasiado en preparar el reconocimiento de español de México.");
            }
            if (startupFailure != null) throw new InvalidOperationException("No pude iniciar el reconocimiento de español de México: " + startupFailure.Message, startupFailure);
        }
        private void Run(string inputWaveFile)
        {
            NativeRecognizer recognizer = null;
            NativeContext context = null;
            NativeGrammar grammar = null;
            object token = null, audio = null;
            NativeAudio microphone = null;
            string grammarPath = Path.Combine(Path.GetTempPath(), "Jarvis-" + Guid.NewGuid().ToString("N") + ".grxml");
            try
            {
                token = MexicanToken();
                if (token == null) throw new InvalidOperationException("No encontré el motor instalado de español de México.");
                recognizer = (NativeRecognizer)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("8A44FFB7-8140-432F-BEC5-1B5FF725BAC8"), true));
                recognizer.SetRecoState(0);
                recognizer.SetRecognizer((NativeToken)token);
                if (inputWaveFile == null)
                {
                    // Desktop capture keeps receiving audio when every window is hidden.
                    microphone = (NativeAudio)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("CF3D2E50-53F2-11D2-960C-00C04F8EE628"), true));
                    microphone.SetDeviceId(UInt32.MaxValue);
                    Guid formatId = new Guid("C31ADBAE-527F-4FF5-A230-F62BB61FF70C");
                    IntPtr format = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WaveFormat)));
                    try
                    {
                        Marshal.StructureToPtr(new WaveFormat { Tag = 1, Channels = 1, SamplesPerSecond = 16000, BytesPerSecond = 32000, BlockAlign = 2, Bits = 16 }, format, false);
                        microphone.SetFormat(ref formatId, format);
                        audio = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0DD1B55E-2EB8-42E2-B8D0-F11594A29477"), true));
                        ((NativeFileStream)audio).SetBaseStream((System.Runtime.InteropServices.ComTypes.IStream)microphone, ref formatId, format);
                    }
                    finally { Marshal.FreeCoTaskMem(format); }
                }
                else
                {
                    audio = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62547D24-2ACA-4A33-8F15-AE95CE1A45BD"), true));
                    ((NativeFileStream)audio).BindToFile(Path.GetFullPath(inputWaveFile), 0, IntPtr.Zero, IntPtr.Zero, 0);
                }
                recognizer.SetInput(audio, true);
                recognizer.CreateRecoContext(out context);
                ulong interests = (1UL << 30) | (1UL << 33) | (1UL << 34) | (1UL << 38) | (1UL << 43);
                context.SetInterest(interests, interests);
                context.CreateGrammar(1, out grammar);
                File.WriteAllText(grammarPath, SpeechGrammar.CreateWindowsGrammar("es-MX"), new System.Text.UTF8Encoding(false));
                grammar.LoadCmdFromFile(grammarPath, 0);
                File.Delete(grammarPath);
                Marshal.ThrowExceptionForHR(grammar.SetRuleState("command", IntPtr.Zero, 1));
                if (!stopping)
                {
                    listening = true;
                    if (microphone != null) microphone.SetState(3, 0);
                    recognizer.SetRecoState(2); // SPRST_ACTIVE_ALWAYS.
                    Report("Español (México) · es-MX listo, también en la bandeja. Di «Vale, me escuchas».");
                }
                ready.Set();
                int polls = 0;
                while (!stopping)
                {
                    if (microphone != null && ++polls % 100 == 0)
                    {
                        AudioStatus status;
                        microphone.GetStatus(out status);
                        Interlocked.Exchange(ref capturedBytes, (long)status.ReadPosition);
                    }
                    NativeEvent value;
                    uint fetched;
                    context.GetEvents(1, out value, out fetched);
                    if (fetched == 0) { Application.DoEvents(); Thread.Sleep(10); continue; }
                    try
                    {
                        if (value.Id == 38 && !stopping) OnRecognition(value.Data);
                        else if (value.Id == 43) Report("Detecté voz, pero no entendí la frase. Prueba «Vale, me escuchas».");
                        else if (value.Id == 34 && !stopping)
                        {
                            listening = false;
                            stopping = true;
                            if (inputWaveFile != null) { Action handler = InputEnded; if (handler != null) handler(); }
                            else { Action<string> handler = Error; if (handler != null) handler("La entrada de audio se detuvo. Revisa el micrófono y vuelve a activarlo."); }
                        }
                    }
                    finally { if (value.Data != IntPtr.Zero && (value.ParamType == 1 || value.ParamType == 2)) Marshal.Release(value.Data); else if (value.Data != IntPtr.Zero && (value.ParamType == 3 || value.ParamType == 4)) Marshal.FreeCoTaskMem(value.Data); }
                }
            }
            catch (Exception ex)
            {
                startupFailure = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                if (ready.IsSet && !stopping) { Action<string> handler = Error; if (handler != null) handler("La escucha de español de México se detuvo: " + startupFailure.Message); }
            }
            finally
            {
                listening = false;
                stopping = true;
                ready.Set();
                if (microphone != null) { try { microphone.SetState(0, 0); } catch (COMException) { } }
                if (recognizer != null) { try { recognizer.SetRecoState(3); } catch (COMException) { } }
                Release(grammar); Release(context); Release(recognizer);
                if (inputWaveFile != null && audio != null) { try { ((NativeFileStream)audio).Close(); } catch (COMException) { } }
                if (!Object.ReferenceEquals(audio, microphone)) Release(audio);
                Release(microphone); Release(token);
                if (File.Exists(grammarPath)) File.Delete(grammarPath);
            }
        }
        private void OnRecognition(IntPtr resultPointer)
        {
            if (!listening || stopping || disposed) return;
            NativePhrase result = null;
            IntPtr phraseMemory = IntPtr.Zero;
            try
            {
                result = (NativePhrase)Marshal.GetObjectForIUnknown(resultPointer);
                string text;
                byte attributes;
                result.GetText(0, UInt32.MaxValue, true, out text, out attributes);
                result.GetPhrase(out phraseMemory);
                PhraseHeader phrase = (PhraseHeader)Marshal.PtrToStructure(phraseMemory, typeof(PhraseHeader));
                int confidence = phrase.Rule.Confidence;
                int wakeConfidence = -1;
                if (phrase.Rule.ElementCount > 0 && phrase.Elements != IntPtr.Zero)
                {
                    PhraseElement firstWord = (PhraseElement)Marshal.PtrToStructure(phrase.Elements, typeof(PhraseElement));
                    if (String.Equals(Marshal.PtrToStringUni(firstWord.LexicalForm), "vale", StringComparison.OrdinalIgnoreCase)) wakeConfidence = firstWord.ActualConfidence;
                }
                bool accepted = SpeechGrammar.AcceptsDesktop(text, confidence, wakeConfidence);
                Report("Oí «" + text + "» · es-MX · confianza " + confidence + (accepted ? "" : " · no ejecutado"));
                Action<string> handler = Heard;
                if (accepted && !stopping && handler != null) handler(text);
            }
            catch (COMException) { Report("No pude leer el resultado de voz. Repite el comando completo con Vale."); }
            catch (TargetInvocationException) { Report("No pude leer el resultado de voz. Repite el comando completo con Vale."); }
            finally { if (phraseMemory != IntPtr.Zero) Marshal.FreeCoTaskMem(phraseMemory); Release(result); }
        }
        private void Report(string message) { Action<string> handler = Diagnostic; if (handler != null) handler(message); }
        private static object Create(string name) { return Activator.CreateInstance(Type.GetTypeFromProgID(name, true)); }
        private static object Call(object value, string name, params object[] args) { return value.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, value, args, CultureInfo.InvariantCulture); }
        private static object Get(object value, string name) { return value.GetType().InvokeMember(name, BindingFlags.GetProperty, null, value, null, CultureInfo.InvariantCulture); }
        private static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
        public void Dispose()
        {
            disposed = true;
            stopping = true;
            listening = false;
            Thread current;
            lock (gate) current = worker;
            if (current != null && current != Thread.CurrentThread) current.Join(5000);
        }

        // Prefixes of the documented SAPI interfaces. Unused vtable slots are
        // intentionally retained; the OneCore classes expose IUnknown, not the
        // classic SAPI Automation/IDispatch interfaces.
        [ComImport, Guid("C2B5F241-DAA0-4507-9E16-5A1EAA2B7A5C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeRecognizer
        {
            void SetPropertyNum(); void GetPropertyNum(); void SetPropertyString(); void GetPropertyString();
            void SetRecognizer(NativeToken token);
            void GetRecognizer();
            void SetInput([MarshalAs(UnmanagedType.IUnknown)] object input, [MarshalAs(UnmanagedType.Bool)] bool allowFormatChanges);
            void GetInputObjectToken(); void GetInputStream();
            void CreateRecoContext(out NativeContext context);
            void GetRecoProfile(); void SetRecoProfile(); void IsSharedInstance(); void GetRecoState();
            void SetRecoState(int state);
        }
        [ComImport, Guid("14056581-E16C-11D2-BB90-00C04F8EE6C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeToken { }
        [ComImport, Guid("12E3CCA9-7518-44C5-A5E7-BA5A79CB929E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeFileStream
        {
            void Read(); void Write(); void Seek(); void SetSize(); void CopyTo(); void Commit(); void Revert(); void LockRegion(); void UnlockRegion(); void Stat(); void Clone();
            void GetFormat();
            void SetBaseStream(System.Runtime.InteropServices.ComTypes.IStream stream, ref Guid formatId, IntPtr waveFormat);
            void GetBaseStream();
            void BindToFile([MarshalAs(UnmanagedType.LPWStr)] string path, int mode, IntPtr formatId, IntPtr waveFormat, ulong events);
            void Close();
        }
        [ComImport, Guid("15806F6E-1D70-4B48-98E6-3B1A007509AB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeAudio
        {
            void Read(); void Write(); void Seek(); void SetSize(); void CopyTo(); void Commit(); void Revert(); void LockRegion(); void UnlockRegion(); void Stat(); void Clone();
            void GetFormat();
            void SetState(int state, ulong reserved);
            void SetFormat(ref Guid formatId, IntPtr waveFormat);
            void GetStatus(out AudioStatus status);
            void SetBufferInfo(); void GetBufferInfo(); void GetDefaultFormat(); void EventHandle(); void GetVolumeLevel(); void SetVolumeLevel(); void GetBufferNotifySize(); void SetBufferNotifySize();
            void GetDeviceId(); void SetDeviceId(uint id);
        }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint SamplesPerSecond, BytesPerSecond;
            public ushort BlockAlign, Bits, ExtraSize;
        }
        [StructLayout(LayoutKind.Sequential)] private struct AudioStatus
        {
            public int FreeBytes;
            public uint NonBlockingBytes;
            public int State;
            public ulong ReadPosition, DevicePosition;
            public uint Level, Reserved;
        }
        [ComImport, Guid("F740A62F-7C15-489E-8234-940A33D9272D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeContext
        {
            void SetNotifySink(); void SetNotifyWindowMessage(); void SetNotifyCallbackFunction(); void SetNotifyCallbackInterface(); void SetNotifyWin32Event(); void WaitForNotifyEvent(); void GetNotifyEventHandle();
            void SetInterest(ulong events, ulong queued);
            void GetEvents(uint count, out NativeEvent value, out uint fetched);
            void GetInfo(); void GetRecognizer();
            void CreateGrammar(ulong id, out NativeGrammar grammar);
        }
        [ComImport, Guid("2177DB29-7F45-47D0-8554-067E91C80502"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativeGrammar
        {
            void ResetGrammar(); void GetRule(); void ClearRule(); void CreateNewState(); void AddWordTransition(); void AddRuleTransition(); void AddResource(); void Commit();
            void GetGrammarId(); void GetRecoContext();
            void LoadCmdFromFile([MarshalAs(UnmanagedType.LPWStr)] string path, int options);
            void LoadCmdFromObject(); void LoadCmdFromResource(); void LoadCmdFromMemory(); void LoadCmdFromProprietaryGrammar();
            [PreserveSig] int SetRuleState([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr reserved, int state);
        }
        [ComImport, Guid("1A5C0354-B621-4B5A-8791-D306ED379E53"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface NativePhrase
        {
            void GetPhrase(out IntPtr phrase);
            void GetSerializedPhrase();
            void GetText(uint start, uint count, [MarshalAs(UnmanagedType.Bool)] bool replacements, [MarshalAs(UnmanagedType.LPWStr)] out string text, out byte attributes);
        }
        [StructLayout(LayoutKind.Sequential)] private struct NativeEvent
        {
            public ushort Id, ParamType;
            public uint Stream;
            public ulong AudioOffset;
            public IntPtr Parameter, Data;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PhraseHeader
        {
            public uint Size;
            public ushort Language, Reserved;
            public ulong GrammarId, StartTime, AudioPosition;
            public uint AudioBytes, RetainedBytes, AudioTime;
            public PhraseRule Rule;
            public IntPtr Properties, Elements;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PhraseRule
        {
            public IntPtr Name;
            public uint Id, FirstElement, ElementCount;
            public IntPtr Next, Child;
            public float EngineConfidence;
            public sbyte Confidence;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PhraseElement
        {
            public uint AudioTime, AudioSizeTime, AudioOffset, AudioSize, RetainedOffset, RetainedSize;
            public IntPtr DisplayText, LexicalForm, Pronunciation;
            public byte Attributes;
            public sbyte RequiredConfidence, ActualConfidence;
            public byte Reserved;
            public float EngineConfidence;
        }
    }
}
