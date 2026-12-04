using System;
using Sandbox.UI;

namespace SpaceBox;

/// <summary>A one-line text box for the computer: Enter hands the text to <see cref="Submitted"/> and clears the box;
/// up/down step through what was entered before (TextEntry's own history).</summary>
public class ShellInput : TextEntry
{
	public Action<string> Submitted { get; set; }

	public ShellInput()
	{
		HistoryMaxItems = 50;
	}

	public override void OnButtonTyped( ButtonEvent e )
	{
		if ( e.Button is "enter" or "pad_enter" or "return" or "kp_enter" )
		{
			e.StopPropagation = true;
			var text = Text ?? "";
			if ( !string.IsNullOrWhiteSpace( text ) ) AddToHistory( text );
			Text = "";
			Submitted?.Invoke( text );
			return;
		}
		base.OnButtonTyped( e );
	}
}

/// <summary>Splits a line with colour tags (<c>[[blue]]text[[/]]</c>, see <see cref="Shell"/>) into styled runs.</summary>
public static class TermMarkup
{
	public readonly record struct Run( string Text, string Classes );

	public static List<Run> Parse( string line )
	{
		var runs = new List<Run>();
		if ( string.IsNullOrEmpty( line ) ) return runs;
		var classes = new List<string>();
		int i = 0;
		var text = new System.Text.StringBuilder();
		while ( i < line.Length )
		{
			if ( line[i] == '[' && i + 1 < line.Length && line[i + 1] == '[' )
			{
				int end = line.IndexOf( "]]", i + 2, StringComparison.Ordinal );
				if ( end > 0 && end - i <= 12 )
				{
					var tag = line[(i + 2)..end];
					if ( tag == "/" || IsTag( tag ) )
					{
						Flush();
						if ( tag == "/" ) classes.Clear(); else classes.Add( "t-" + tag );
						i = end + 2;
						continue;
					}
				}
			}
			text.Append( line[i] );
			i++;
		}
		Flush();
		return runs;

		void Flush()
		{
			if ( text.Length == 0 ) return;
			runs.Add( new Run( NoToken( text.ToString() ), string.Join( " ", classes ) ) );
			text.Clear();
		}
	}

	/// <summary>Labels read text starting with '#' as a translation token; a zero-width space in front keeps it literal.</summary>
	public static string NoToken( string s ) => s is not null && s.StartsWith( '#' ) ? "​" + s : s;

	static bool IsTag( string t ) => t is "blue" or "green" or "cyan" or "magenta" or "yellow" or "red" or "dim" or "bold";
}
