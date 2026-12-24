using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ChessMinigameTests
    {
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
            Assert.AreEqual(5, HudChessState.GetPieceImageIndex(chess.GetPiece(4, 0)));
            Assert.AreEqual(11, HudChessState.GetPieceImageIndex(chess.GetPiece(4, 7)));

            // White screen orientation: (col=4, row=7) -> board (4, 0) White King at bottom.
            Assert.AreEqual((4, 0), chess.ScreenToBoard(4, 7));

            chess.HandleStartGame(BoardId, ChessColor.White);
            Assert.AreEqual(HudChessPhase.MyTurn, chess.Phase);

            // Move e2 pawn (4, 1) to (4, 3), then server rejects -> rollback restores pawn at (4, 1).
            Assert.IsNull(chess.ClickSquare(4, 1, out _));
            Assert.AreEqual((4, 1), chess.SelectedSquare);
            Assert.AreEqual((4, 1, 4, 3), chess.ClickSquare(4, 3, out var sent));
            Assert.AreEqual("Move in progress.", sent);
            Assert.AreEqual((4, 3), chess.SelectedSquare);
            Assert.AreEqual(HudChessPhase.AwaitingMoveResponse, chess.Phase);
            var errMsg = chess.HandleMoveResponse(BoardId, (ChessMoveResult)(-101));
            Assert.IsTrue(errMsg.Contains("cannot move that far", StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(HudChessPhase.MyTurn, chess.Phase);
            Assert.AreEqual(HudChessPieceKind.Pawn, chess.GetPiece(4, 1).Kind);
            Assert.AreEqual(HudChessPieceKind.None, chess.GetPiece(4, 3).Kind);

            // Valid e2 -> e4 accepted by server.
            chess.ClickSquare(4, 3, out _); // the refused move left the frame on e4
            chess.ClickSquare(4, 1, out _);
            var okMove = chess.ClickSquare(4, 3, out _);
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
            Assert.AreEqual("You are victorious!  To join a game, select and use the game board.", endMsg);
            Assert.AreEqual(HudChessPhase.Idle, chess.Phase);
            Assert.IsFalse(chess.IsActive);
        }

        [TestMethod]
        public void HudChessState_RefusesIllegalMovesAndReportsCheckAndMate()
        {
            var chess = Start(ChessColor.White);
            chess.ClickSquare(3, 0, out _);
            Assert.IsNull(chess.ClickSquare(3, 3, out var refused)); // queen through its own pawn
            Assert.AreEqual("You can only move through empty squares, try again.  It is your turn to move.", refused);
            Assert.IsNull(chess.SelectedSquare);

            // Fool's mate against us.
            Assert.IsNotNull(Play(chess, 5, 1, 5, 2));
            Reply(chess, 4, 6, 4, 4);
            Assert.IsNotNull(Play(chess, 6, 1, 6, 3));
            Assert.AreEqual("You have been checkmated!", Reply(chess, 3, 7, 7, 3));
            Assert.IsNull(Play(chess, 0, 1, 0, 2)); // does not answer the check

            // The same as Black.
            chess = Start(ChessColor.Black);
            Reply(chess, 5, 1, 5, 2);
            Play(chess, 4, 6, 4, 4);
            chess.HandleMoveResponse(BoardId, ChessMoveResult.OKMoveToEmptySquare);
            Reply(chess, 6, 1, 6, 3);
            chess.ClickSquare(3, 7, out _);
            Assert.IsNotNull(chess.ClickSquare(7, 3, out var mate));
            Assert.AreEqual("You have checkmated your opponent!", mate);
        }

        [TestMethod]
        public void HudChessState_EnPassantOnlyRightAfterTheDoubleStep()
        {
            var chess = Start(ChessColor.White);
            Play(chess, 4, 1, 4, 3);
            Reply(chess, 0, 6, 0, 5);
            Play(chess, 4, 3, 4, 4);
            Reply(chess, 3, 6, 3, 4);
            Assert.IsNotNull(Play(chess, 4, 4, 3, 5));
            Assert.AreEqual(HudChessPieceKind.None, chess.GetPiece(3, 4).Kind);
        }

        [TestMethod]
        public void HudChessState_RefusedCaptureAndGameOverKeepTheBoardsSides()
        {
            var chess = Start(ChessColor.White);
            Play(chess, 4, 1, 4, 3);
            Reply(chess, 3, 6, 3, 4);
            chess.ClickSquare(4, 3, out _);
            Assert.IsNotNull(chess.ClickSquare(3, 4, out _));
            chess.HandleMoveResponse(BoardId, ChessMoveResult.BadMoveInvalidCommand);
            Assert.IsNull(chess.ClickSquare(3, 3, out var refused)); // the frame is on their restored pawn
            Assert.AreEqual("The selected piece is not yours, try again.  It is your turn to move.", refused);

            chess = Start(ChessColor.Black);
            chess.HandleGameOver(BoardId, -1);
            Assert.AreEqual((7, 0), chess.ScreenToBoard(0, 0));
        }

        private const uint BoardId = 0x70003333u;

        private static HudChessState Start(ChessColor team)
        {
            var chess = new HudChessState();
            chess.BeginJoin(BoardId);
            chess.HandleJoinResponse(BoardId, team);
            chess.HandleStartGame(BoardId, ChessColor.White);
            return chess;
        }

        // our move, accepted by the server when the client's own rules let it out
        private static (int, int, int, int)? Play(HudChessState chess, int fromX, int fromY, int toX, int toY)
        {
            chess.ClickSquare(fromX, fromY, out _);
            var move = chess.ClickSquare(toX, toY, out _);
            if (move != null)
                chess.HandleMoveResponse(BoardId, ChessMoveResult.OKMoveToEmptySquare);
            return move;
        }

        private static string Reply(HudChessState chess, int fromX, int fromY, int toX, int toY)
            => chess.HandleOpponentTurn(BoardId, chess.Team == 0 ? ChessColor.Black : ChessColor.White,
                new GameMoveData(ChessMoveType.FromTo, 0u, fromX, fromY, toX, toY, 0u));

        [TestMethod]
        public void HudController_MountsRetailMiniGamePanelAndDispatchesBoardAndButtons()
        {
            if (!RetailDats.TryLoad())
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
                if (grid.BoardPieceTextures.Contains(drawList.Quads[i].TextureId))
                    pieceQuads++;
            Assert.AreEqual(32, pieceQuads, "Expected 32 retail chess piece icons drawn on initial board.");

            // Click White e2 pawn (col 4, row 6) then e4 (col 4, row 4).
            var e2X = grid.Bounds.X + (int)(grid.Bounds.Width * 4.5f / 8f);
            var e2Y = grid.Bounds.Y + (int)(grid.Bounds.Height * 6.5f / 8f);
            var e4Y = grid.Bounds.Y + (int)(grid.Bounds.Height * 4.5f / 8f);
            hud.HandleMouseMove(e2X, e2Y);
            grid.Clicked?.Invoke(grid);
            Assert.AreEqual((4, 1), hud.Chess.SelectedSquare);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(grid.Children[6 * 8 + 4].FindById(0x10000179u).Visible, "The picked square shows the template's frame.");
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
            hud.RespondToConfirmation(true);
            Assert.AreEqual(1, quitCount);
            Assert.IsFalse(hud.MiniGameActive);

            // A normal end leaves the panel and indicator, and Resign then only sends the quit; an aborted game closes both.
            hud.BeginChessGame(0x70002222u);
            hud.ApplyChessGameOver(0x70002222u, -1);
            Assert.IsTrue(hud.MiniGameActive);
            resignBtn.Clicked?.Invoke(resignBtn);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(2, quitCount);
            Assert.IsTrue(hud.MiniGameActive);
            Assert.AreEqual(HudPanelTab.MiniGame, hud.ActiveTab);
            hud.BeginChessGame(0x70002222u);
            hud.ApplyChessGameOver(0x70002222u, -2);
            Assert.IsFalse(hud.MiniGameActive);
            Assert.IsFalse(hud.ShowPanelsDock);
        }
    }
}
