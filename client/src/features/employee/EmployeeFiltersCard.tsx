import dayjs from 'dayjs'
import { Button, Card, DatePicker, Form, InputNumber, Select } from 'antd'
import { ArrowClockwise, Funnel, MagnifyingGlass } from '@phosphor-icons/react'
import { statusOptions } from './statusMeta'
import { type FilterFormValues, type FilterValues } from './filters'
import './employee.css'

type EmployeeFiltersCardProps = {
  values: FilterValues
  onApply: (values: FilterFormValues) => void
  onReset: () => void
}

export default function EmployeeFiltersCard({
  values,
  onApply,
  onReset,
}: EmployeeFiltersCardProps) {
  return (
    <Card className="employee-filter-card" bordered={false}>
      <div className="employee-card-heading">
        <div className="employee-filter-title">
          <Funnel size={20} weight="regular" aria-hidden="true" />
          <div>
            <strong>Фильтры очереди</strong>
            <span>Сужайте выборку по условиям заявки</span>
          </div>
        </div>
        <Button icon={<ArrowClockwise size={17} />} onClick={onReset}>
          Сбросить
        </Button>
      </div>
      <Form
        className="employee-filter-form"
        layout="vertical"
        initialValues={{
          ...values,
          createdFrom: values.createdFrom
            ? dayjs(values.createdFrom)
            : undefined,
          createdTo: values.createdTo ? dayjs(values.createdTo) : undefined,
        }}
        onFinish={onApply}
        key={JSON.stringify(values)}
      >
        <Form.Item label="Статус" name="status">
          <Select
            allowClear
            placeholder="Любой статус"
            options={statusOptions}
          />
        </Form.Item>
        <Form.Item label="Сумма от, BYN" name="minAmount">
          <InputNumber min={0} precision={2} placeholder="Без ограничения" />
        </Form.Item>
        <Form.Item label="Сумма до, BYN" name="maxAmount">
          <InputNumber min={0} precision={2} placeholder="Без ограничения" />
        </Form.Item>
        <Form.Item label="Балл от" name="minScore">
          <InputNumber min={0} max={100} precision={0} placeholder="0" />
        </Form.Item>
        <Form.Item label="Балл до" name="maxScore">
          <InputNumber min={0} max={100} precision={0} placeholder="100" />
        </Form.Item>
        <Form.Item label="Дата от" name="createdFrom">
          <DatePicker className="employee-date-picker" format="DD.MM.YYYY" />
        </Form.Item>
        <Form.Item label="Дата до" name="createdTo">
          <DatePicker className="employee-date-picker" format="DD.MM.YYYY" />
        </Form.Item>
        <Form.Item label="Сортировка" name="sortBy">
          <Select
            options={[
              { value: 'CreatedAt', label: 'Дата подачи' },
              { value: 'Amount', label: 'Сумма' },
              { value: 'Score', label: 'Балл скоринга' },
              { value: 'Status', label: 'Статус' },
            ]}
          />
        </Form.Item>
        <Form.Item label="Порядок" name="descending">
          <Select
            options={[
              { value: true, label: 'Сначала новые / большие' },
              { value: false, label: 'Сначала старые / меньшие' },
            ]}
          />
        </Form.Item>
        <Button
          className="employee-filter-submit"
          htmlType="submit"
          type="primary"
          icon={<MagnifyingGlass size={18} />}
        >
          Применить
        </Button>
      </Form>
    </Card>
  )
}
