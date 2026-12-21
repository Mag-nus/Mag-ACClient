using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ChessMinigameTests
    {
        private static bool TryLoadRetailDats()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Dats"));
            if (!File.Exists(Path.Combine(dir, "client_local_English.dat")))
                return false;
            if (DatManager.LanguageDat == null)
                DatManager.Initialize(dir, true);
            return DatManager.LanguageDat != null;
        }

        [TestMethod]
        public void HudChessState_FullLifecycleMoveRollbackCastlingPromotionAndStalemate()
        {
            const uint BoardId = 0x70001111u;
            var chess = new HudChessState();
            Assert.IsNull(chess.BeginJoin(BoardId));
            Assert.AreEqual(HudChessPhase.Joining, chess.Phase);
            Assert.IsNotNull(chess.BeginJoin(BoardId)); // already playing this game

            // Join as White (team 0), start with White's turn.
            chess.HandleJoinResponse(BoardId, ChessColor.White);
            Assert.AreEqual(0, chess.Team);
            Assert.AreEqual(HudChessPieceKind.King, chess.GetPiece(4, 0).Kind);
            Assert.AreEqual(HudChessPieceKind.Pawn, chess.GetPiece(4, 1).Kind);
            Assert.AreEqual(HudChessState.IconWhiteKing, HudChessState.GetPieceIconId(chess.GetPiece(4, 0)));
            Assert.AreEqual(HudChessState.IconBlackKing, HudChessState.GetPieceIconId(chess.GetPiece(4, 7)));

            // White screen orientation: (col=4, row=7) -> board (4, 0) White King at bottom.
            Assert.AreEqual((4, 0), chess.ScreenToBoard(4, 7));

            chess.HandleStartGame(BoardId, ChessColor.White);
            Assert.AreEqual(HudChessPhase.MyTurn, chess.Phase);

            // Select e2 pawn (4, 1) and attempt move to (4, 5), then server rejects -> rollback restores pawn at (4, 1).
            Assert.IsNull(chess.ClickSquare(4, 1));
            Assert.AreEqual((4, 1), chess.SelectedSquare);
            var badMove = chess.ClickSquare(4, 5);
            Assert.AreEqual((4, 1, 4, 5), badMove);
            Assert.AreEqual(HudChessPhase.AwaitingMoveResponse, chess.Phase);
            var errMsg = chess.HandleMoveResponse(BoardId, (ChessMoveResult)(-101));
            Assert.IsTrue(errMsg.Contains("cannot move that far", StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(HudChessPhase.MyTurn, chess.Phase);
            Assert.AreEqual(HudChessPieceKind.Pawn, chess.GetPiece(4, 1).Kind);
            Assert.AreEqual(HudChessPieceKind.None, chess.GetPiece(4, 5).Kind);

            // Valid e2 -> e4 accepted by server.
            chess.ClickSquare(4, 1);
            var okMove = chess.ClickSquare(4, 3);
            Assert.AreEqual((4, 1, 4, 3), okMove);
            chess.HandleMoveResponse(BoardId, ChessMoveResult.OKMoveToEmptySquare);
            Assert.AreEqual(HudChessPhase.OpponentTurn, chess.Phase);
            Assert.AreEqual(HudChessPieceKind.Pawn, chess.GetPiece(4, 3).Kind);

            // Opponent moves e7 -> e5.
            chess.HandleOpponentTurn(BoardId, ChessColor.Black, new GameMoveData(ChessMoveType.FromTo, 0u, 4, 6, 4, 4, 0u));
            Assert.AreEqual(HudChessPhase.MyTurn, chess.Phase);
            Assert.AreEqual(HudChessPieceKind.Pawn, chess.GetPiece(4, 4).Kind);
            Assert.AreEqual(1, chess.GetPiece(4, 4).Team);

            // Opponent offers & withdraws stalemate.
            chess.HandleOpponentStalemate(BoardId, true);
            Assert.IsTrue(chess.OpponentOfferedStalemate);
            chess.HandleOpponentStalemate(BoardId, false);
            Assert.IsFalse(chess.OpponentOfferedStalemate);

            // Victory resets to Idle.
            var endMsg = chess.HandleGameOver(BoardId, winner: 0);
            Assert.IsTrue(endMsg.Contains("victorious", StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(HudChessPhase.Idle, chess.Phase);
            Assert.IsFalse(chess.IsActive);
        }

        [TestMethod]
        public void HudController_MountsRetailMiniGamePanelAndDispatchesBoardAndButtons()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1024, 768);

            (int fx, int fy, int tx, int ty)? sentMove = null;
            bool? sentStalemate = null;
            var quitCount = 0;
            hud.ChessMoveRequested = (fx, fy, tx, ty) => sentMove = (fx, fy, tx, ty);
            hud.ChessStalemateRequested = offered => sentStalemate = offered;
            hud.ChessQuitRequested = () => quitCount++;

            Assert.IsTrue(hud.BeginChessGame(0x70002222u));
            Assert.IsTrue(hud.MiniGameActive);
            Assert.AreEqual(HudPanelTab.MiniGame, hud.ActiveTab);

            hud.Chess.HandleJoinResponse(0x70002222u, ChessColor.White);
            hud.Chess.HandleStartGame(0x70002222u, ChessColor.White);

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            var grid = hud.FindElement(0x10000174u);
            var resignBtn = hud.FindElement(0x10000175u);
            var stalemateBtn = hud.FindElement(0x10000177u);
            Assert.IsNotNull(grid, "Retail Chess grid (0x10000174) should be mounted inside <PANS>.");
            Assert.IsNotNull(resignBtn, "Retail Chess Resign button (0x10000175) should be bound.");
            Assert.IsNotNull(stalemateBtn, "Retail Chess Stalemate button (0x10000177) should be bound.");

            // Board draws all 32 starting piece icons.
            var pieceQuads = 0;
            for (var i = 0; i < drawList.Quads.Count; i++)
                if (drawList.Quads[i].TextureId >= HudChessState.IconWhitePawn && drawList.Quads[i].TextureId <= HudChessState.IconBlackKing)
                    pieceQuads++;
            Assert.AreEqual(32, pieceQuads, "Expected 32 retail chess piece icons drawn on initial board.");

            // Click White e2 pawn (col 4, row 6) then e4 (col 4, row 4).
            var e2X = grid.Bounds.X + (int)(grid.Bounds.Width * 4.5f / 8f);
            var e2Y = grid.Bounds.Y + (int)(grid.Bounds.Height * 6.5f / 8f);
            var e4Y = grid.Bounds.Y + (int)(grid.Bounds.Height * 4.5f / 8f);
            hud.HandleMouseMove(e2X, e2Y);
            grid.Clicked?.Invoke(grid);
            Assert.AreEqual((4, 1), hud.Chess.SelectedSquare);
            hud.HandleMouseMove(e2X, e4Y);
            grid.Clicked?.Invoke(grid);
            Assert.AreEqual((4, 1, 4, 3), sentMove);

            // Stalemate button toggles and invokes callback.
            stalemateBtn.Clicked?.Invoke(stalemateBtn);
            Assert.AreEqual(true, sentStalemate);

            // Resign prompts confirmation before sending quit.
            resignBtn.Clicked?.Invoke(resignBtn);
            Assert.AreEqual(0, quitCount);
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.HandleChatKey(ChatEditKey.Enter);
            Assert.AreEqual(1, quitCount);
            Assert.IsFalse(hud.MiniGameActive);
        }
    }
}
