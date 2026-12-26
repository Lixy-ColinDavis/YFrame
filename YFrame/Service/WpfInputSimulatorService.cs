using System.Runtime.InteropServices;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// 基于 Win32 SendInput 的键盘输入模拟服务。
/// </summary>
public sealed class WpfInputSimulatorService : IInputSimulatorService
{
    /// <summary>键盘输入类型。</summary>
    private const uint InputKeyboard = 1;

    /// <summary>按键释放标志。</summary>
    private const uint KeyeventfKeyUp = 0x0002;

    /// <summary>键盘输入结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Keybdinput
    {
        /// <summary>虚拟键码。</summary>
        public ushort WVk;

        /// <summary>硬件扫描码。</summary>
        public ushort WScan;

        /// <summary>输入标志。</summary>
        public uint DwFlags;

        /// <summary>时间戳。</summary>
        public uint Time;

        /// <summary>附加信息。</summary>
        public UIntPtr DwExtraInfo;
    }

    /// <summary>鼠标输入结构，保留用于 Win32 联合体布局。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouseinput
    {
        /// <summary>X 坐标。</summary>
        public int Dx;

        /// <summary>Y 坐标。</summary>
        public int Dy;

        /// <summary>鼠标数据。</summary>
        public uint MouseData;

        /// <summary>鼠标标志。</summary>
        public uint DwFlags;

        /// <summary>时间戳。</summary>
        public uint Time;

        /// <summary>附加信息。</summary>
        public UIntPtr DwExtraInfo;
    }

    /// <summary>硬件输入结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Hardwareinput
    {
        /// <summary>消息编号。</summary>
        public uint Msg;

        /// <summary>低字参数。</summary>
        public ushort WParamL;

        /// <summary>高字参数。</summary>
        public ushort WParamH;
    }

    /// <summary>输入联合体。</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        /// <summary>鼠标输入。</summary>
        [FieldOffset(0)] public Mouseinput Mi;

        /// <summary>键盘输入。</summary>
        [FieldOffset(0)] public Keybdinput Ki;

        /// <summary>硬件输入。</summary>
        [FieldOffset(0)] public Hardwareinput Hi;
    }

    /// <summary>SendInput 输入结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        /// <summary>输入类型。</summary>
        public uint Type;

        /// <summary>输入数据。</summary>
        public InputUnion U;
    }

    /// <summary>发送输入事件。</summary>
    /// <param name="nInputs">输入数量。</param>
    /// <param name="pInputs">输入数组。</param>
    /// <param name="cbSize">单个输入结构大小。</param>
    /// <returns>成功注入的输入数量。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(
        uint nInputs,
        [In] Input[] pInputs,
        int cbSize);

    /// <summary>模拟按下并释放一个虚拟键。</summary>
    /// <param name="virtualKey">虚拟键码。</param>
    public void SendKey(ushort virtualKey)
    {
        var inputs = new Input[2];
        inputs[0].Type = InputKeyboard;
        inputs[0].U.Ki.WVk = virtualKey;

        inputs[1].Type = InputKeyboard;
        inputs[1].U.Ki.WVk = virtualKey;
        inputs[1].U.Ki.DwFlags = KeyeventfKeyUp;

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }
}
