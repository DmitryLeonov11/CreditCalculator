import { Alert, Form, Input, InputNumber, Modal } from 'antd'
import type { FormInstance } from 'antd'
import type {
  ApproveApplicationRequest,
  RejectApplicationRequest,
} from '../../api/applications.types'
import type { Decision } from './EmployeeApplicationDetails'

export type DecisionValues = ApproveApplicationRequest &
  RejectApplicationRequest

type EmployeeDecisionModalProps = {
  decision: Decision | null
  form: FormInstance<DecisionValues>
  busy: boolean
  onCancel: () => void
  onOk: () => void
}

export default function EmployeeDecisionModal({
  decision,
  form,
  busy,
  onCancel,
  onOk,
}: EmployeeDecisionModalProps) {
  return (
    <Modal
      title={decision === 'approve' ? 'Условия одобрения' : 'Отклонение заявки'}
      open={decision !== null}
      onCancel={onCancel}
      onOk={onOk}
      okText={decision === 'approve' ? 'Одобрить заявку' : 'Отклонить заявку'}
      cancelText="Вернуться"
      okButtonProps={{ danger: decision === 'reject', loading: busy }}
      destroyOnClose
    >
      {decision === 'reject' ? (
        <Form form={form} layout="vertical" preserve={false}>
          <Form.Item
            label="Комментарий к отказу"
            name="comment"
            rules={[
              {
                required: true,
                whitespace: true,
                message: 'Укажите причину отказа.',
              },
              {
                max: 1000,
                message: 'Комментарий должен быть не длиннее 1000 символов.',
              },
            ]}
          >
            <Input.TextArea
              rows={4}
              maxLength={1000}
              showCount
              placeholder="Опишите причину решения"
            />
          </Form.Item>
        </Form>
      ) : (
        <Form form={form} layout="vertical" preserve={false}>
          <Alert
            className="employee-approval-hint"
            type="info"
            showIcon
            message="Можно скорректировать предложение"
            description="После одобрения по этим условиям для клиента сохранится график платежей."
          />
          <Form.Item
            label="Сумма, BYN"
            name="amount"
            rules={[{ required: true, message: 'Укажите сумму.' }]}
          >
            <InputNumber
              min={0.01}
              precision={2}
              className="employee-modal-input"
            />
          </Form.Item>
          <Form.Item
            label="Срок, месяцев"
            name="termMonths"
            rules={[{ required: true, message: 'Укажите срок.' }]}
          >
            <InputNumber
              min={1}
              max={360}
              precision={0}
              className="employee-modal-input"
            />
          </Form.Item>
          <Form.Item
            label="Ставка, % годовых"
            name="interestRate"
            rules={[{ required: true, message: 'Укажите ставку.' }]}
          >
            <InputNumber
              min={0}
              max={60}
              precision={2}
              className="employee-modal-input"
            />
          </Form.Item>
          <Form.Item
            label="Комментарий клиенту (необязательно)"
            name="comment"
            rules={[
              {
                max: 1000,
                message: 'Комментарий должен быть не длиннее 1000 символов.',
              },
            ]}
          >
            <Input.TextArea
              rows={3}
              maxLength={1000}
              showCount
              placeholder="Например, условия одобрения"
            />
          </Form.Item>
        </Form>
      )}
    </Modal>
  )
}
