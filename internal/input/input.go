package input

const (
	ButtonLeft   uint8 = 0x01
	ButtonMiddle uint8 = 0x02
	ButtonRight  uint8 = 0x04
)

type TouchPhase uint8

const (
	TouchBegan TouchPhase = iota + 1
	TouchMoved
	TouchEnded
	TouchCancelled
)

type Touch struct {
	ID    int64
	Phase TouchPhase
	X     int
	Y     int
}
