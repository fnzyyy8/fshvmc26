using System;
using System.Text;

namespace VmControl;

/// <summary>Teks log yang bertambah di bawah. Bagian lama dibuang supaya tidak membesar terus.</summary>
public class TextLog
{
    const int Max = 200000;
    readonly StringBuilder text = new StringBuilder();

    public event Action<string> Appended;
    public event Action Replaced;

    public string Text => text.ToString();

    public void Append(string line)
    {
        if (text.Length > Max)
        {
            text.Remove(0, text.Length - Max / 2);
            Replaced?.Invoke();
        }
        text.Append(line).Append('\n');
        Appended?.Invoke(line + "\n");
    }

    public void Set(string value)
    {
        text.Clear().Append(value);
        Replaced?.Invoke();
    }
}
