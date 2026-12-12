Imports System.Collections.Generic
Imports System.Linq

Public Enum ShelfKind
    File
    Folder
End Enum

Public NotInheritable Class ShelfEntry
    Public ReadOnly Property Name As String
    Public ReadOnly Property Caption As String
    Public ReadOnly Property Mark As String
    Public ReadOnly Property Accent As String
    Public ReadOnly Property Kind As ShelfKind
    Public ReadOnly Property Children As IReadOnlyList(Of String)
    Public Property IsOpen As Boolean
    Public ReadOnly Property HasContents As Boolean
        Get
            Return Children.Count > 0
        End Get
    End Property
    Public ReadOnly Property StateName As String
        Get
            If Kind = ShelfKind.File Then Return "FILE"
            Return If(IsOpen, "OPEN", "CLOSED") & " / " & If(HasContents, "FILLED", "EMPTY")
        End Get
    End Property

    Public Sub New(name As String, caption As String, mark As String, accent As String, kind As ShelfKind,
                   opened As Boolean, ParamArray childNames As String())
        Me.Name = name
        Me.Caption = caption
        Me.Mark = mark
        Me.Accent = accent
        Me.Kind = kind
        Me.IsOpen = opened
        Children = Array.AsReadOnly(childNames)
    End Sub

    Public Sub Toggle()
        If Kind = ShelfKind.Folder Then IsOpen = Not IsOpen
    End Sub
End Class

Public Module Catalog
    Public Function NewStudy() As List(Of ShelfEntry)
        Return New List(Of ShelfEntry) From {
            New ShelfEntry("Field notes", "Small observations, kept close.", "PDF", "C44C35", ShelfKind.File, False),
            New ShelfEntry("Blue hour", "Frames from the evening.", "MOV", "283C6C", ShelfKind.File, False),
            New ShelfEntry("Paper & ink", "A folder for nothing, yet.", "01", "B46F2B", ShelfKind.Folder, False),
            New ShelfEntry("Workshop", "The work in progress.", "02", "B46F2B", ShelfKind.Folder, False, "Materials.pdf", "Measurements.txt", "Assembly.png"),
            New ShelfEntry("Collected things", "Odds, ends, and good finds.", "ZIP", "C68638", ShelfKind.File, False),
            New ShelfEntry("A quiet signal", "Evening listening notes.", "WAV", "5C806D", ShelfKind.File, False),
            New ShelfEntry("Inbox", "Open and ready for something.", "03", "B46F2B", ShelfKind.Folder, True),
            New ShelfEntry("Proofs", "A few things to look through.", "04", "B46F2B", ShelfKind.Folder, True, "Cover proof.png", "Palette.txt")
        }
    End Function

    Public Function Matching(items As IEnumerable(Of ShelfEntry), query As String, scope As String) As List(Of ShelfEntry)
        Dim needle = If(query, String.Empty).Trim()
        Return items.Where(Function(item)
                               Dim scoped = scope = "All" OrElse
                                   (scope = "Files" AndAlso item.Kind = ShelfKind.File) OrElse
                                   (scope = "Folders" AndAlso item.Kind = ShelfKind.Folder)
                               Return scoped AndAlso (item.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) OrElse
                                   item.Mark.Contains(needle, StringComparison.OrdinalIgnoreCase) OrElse
                                   item.Children.Any(Function(child) child.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                           End Function).ToList()
    End Function
End Module
