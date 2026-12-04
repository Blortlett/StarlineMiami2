using System;

namespace SpaceBox;

/// <summary>A file or folder on a <see cref="VirtualFs"/>.</summary>
public sealed class FsNode
{
	public string Name { get; set; }
	public FsNode Parent { get; set; }
	public bool IsDir { get; init; }

	/// <summary>Folder contents by name (folders only).</summary>
	public SortedDictionary<string, FsNode> Children { get; } = new( StringComparer.Ordinal );

	/// <summary>Text of a file.</summary>
	public string Content { get; set; } = "";

	/// <summary>A program: the computer app it starts (e.g. "terminal"), or null for a plain file.</summary>
	public string App { get; init; }

	public bool IsExecutable => App is not null;

	/// <summary>Absolute path, e.g. "/apps/chat" ("/" for the root).</summary>
	public string Path
	{
		get
		{
			if ( Parent is null ) return "/";
			var parts = new List<string>();
			for ( var n = this; n.Parent is not null; n = n.Parent ) parts.Add( n.Name );
			parts.Reverse();
			return "/" + string.Join( "/", parts );
		}
	}

	public int Size => IsDir ? Children.Count : Content.Length;
}

/// <summary>
/// A computer's disk: folders and text files in memory, kept by the host (<see cref="StationComputer"/>). Lost when the
/// server restarts. Home (<c>~</c>) is the root for now. Limits keep one player from filling the host's memory.
/// </summary>
public sealed class VirtualFs
{
	public const int MaxNodes = 400;
	public const int MaxFileLength = 16 * 1024;
	public const int MaxNameLength = 48;

	public FsNode Root { get; } = new() { Name = "", IsDir = true };

	/// <summary>Home folder (<c>~</c>).</summary>
	public FsNode Home => Root;

	int _count = 1;

	/// <summary>A fresh disk: the root and /apps with the two programs.</summary>
	public static VirtualFs CreateDefault( string hostname )
	{
		var fs = new VirtualFs();
		var apps = fs.Add( fs.Root, new FsNode { Name = "apps", IsDir = true } );
		fs.Add( apps, new FsNode { Name = "terminal", App = "terminal", Content = "ELF terminal emulator" } );
		fs.Add( apps, new FsNode { Name = "chat", App = "chat", Content = "ELF station relay chat client" } );
		fs.Add( fs.Root, new FsNode
		{
			Name = "readme.txt",
			Content = $"Welcome to {hostname}.\n\nType 'help' to see what this terminal can do.\nPrograms live in /apps - type a program's name to run it.\nFiles you make here are wiped when the station's server restarts.",
		} );
		return fs;
	}

	public FsNode Add( FsNode dir, FsNode node )
	{
		node.Parent = dir;
		dir.Children[node.Name] = node;
		_count++;
		return node;
	}

	public bool Full => _count >= MaxNodes;

	public void Remove( FsNode node )
	{
		if ( node.Parent is null ) return;
		node.Parent.Children.Remove( node.Name );
		_count -= Count( node );
		node.Parent = null;
	}

	static int Count( FsNode n ) => 1 + (n.IsDir ? n.Children.Values.Sum( Count ) : 0);

	/// <summary>Why <paramref name="name"/> can't be a file name, or null.</summary>
	public static string BadName( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name is "." or ".." ) return "invalid name";
		if ( name.Length > MaxNameLength ) return "file name too long";
		foreach ( var ch in name )
			if ( !(char.IsLetterOrDigit( ch ) || ch is '.' or '_' or '-') ) return "only letters, digits, '.', '_' and '-' allowed";
		return null;
	}

	/// <summary>The node at <paramref name="path"/> (absolute, ~, or relative to <paramref name="cwd"/>), or null.</summary>
	public FsNode Resolve( string path, FsNode cwd )
	{
		if ( string.IsNullOrEmpty( path ) ) return cwd;
		FsNode at = cwd;
		if ( path.StartsWith( '/' ) ) at = Root;
		else if ( path == "~" || path.StartsWith( "~/" ) ) { at = Home; path = path[1..]; }

		foreach ( var part in path.Split( '/', StringSplitOptions.RemoveEmptyEntries ) )
		{
			if ( part == "." ) continue;
			if ( part == ".." ) { at = at.Parent ?? at; continue; }
			if ( !at.IsDir || !at.Children.TryGetValue( part, out var next ) ) return null;
			at = next;
		}
		return at;
	}

	/// <summary>Split <paramref name="path"/> into its existing parent folder and last name (for making a new file).</summary>
	public (FsNode Dir, string Name) ResolveParent( string path, FsNode cwd )
	{
		path = path.TrimEnd( '/' );
		int slash = path.LastIndexOf( '/' );
		if ( slash < 0 ) return (cwd, path);
		var dirPath = slash == 0 ? "/" : path[..slash];
		return (Resolve( dirPath, cwd ), path[(slash + 1)..]);
	}

	/// <summary>How the prompt shows a folder: "~" for home, "~/apps" under it.</summary>
	public string Display( FsNode dir )
	{
		if ( dir == Home ) return "~";
		var p = dir.Path;
		var home = Home.Path;
		if ( home == "/" ) return "~" + p;
		return p.StartsWith( home + "/" ) ? "~" + p[home.Length..] : p;
	}
}
